// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Llm;

/// <summary>
/// The model settings an admin changes in daph (GET/PUT/DELETE /v1/settings). The API key is never sent back.
/// <c>Enabled</c> is false while AI mode is off: no model is set up, or an admin switched it off.
/// </summary>
internal sealed record ModelSettingsDto(
    bool Enabled, string Provider, string? BaseUrl, string Model, bool Cloud, bool ApiKeySet, string? ApiKeyHint, bool Saved);

/// <summary>
/// A change of the model settings. <see cref="ApiKey"/>: null keeps the saved key, "" removes it, any other value
/// replaces it.
/// </summary>
internal sealed record ModelSettingsRequest(string? Provider, string? BaseUrl, string? Model, bool? Cloud, string? ApiKey);

/// <summary>
/// What is written to the settings file. <c>Enabled</c> false: AI mode was switched off; the file then holds no address,
/// model or key. Files written before the switch existed have no <c>Enabled</c> and mean on.
/// </summary>
internal sealed record StoredModel(
    string Provider, string? BaseUrl, string Model, string ApiKey, bool Cloud, bool Enabled = true, bool IgnoreEnvironmentKey = false);

/// <summary>A change that cannot be used, with the fields to fix.</summary>
internal sealed class ModelSettingsException(Dictionary<string, string[]> errors) : Exception("The model settings are not valid.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// The model in use, and whether AI mode is on. It starts from the <c>Llm</c> settings: AI mode is on only when they set
/// up a model (<see cref="LlmOptions.IsConfigured"/>). An admin's change in daph is saved to
/// <see cref="LlmOptions.SettingsFile"/> and wins over them, also after a restart. A change takes effect at once:
/// answers already running finish with the model they started with. Switching off (<see cref="Disable"/>) is different:
/// it stops running answers, closes the model's connections and wipes the saved key.
/// </summary>
internal sealed partial class ModelSettings : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly LlmOptions configured;

    /// <summary>True when an admin may point the model at <paramref name="url"/> (<see cref="LlmOptions.AllowedHosts"/>).</summary>
    private bool HostAllowed(Uri url)
    {
        IEnumerable<string> allowed = configured.AllowedHosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(["api.openai.com", "api.anthropic.com"]);
        if (configured.BaseUrl is { } startup)
        {
            allowed = allowed.Append(startup.Host);
        }
        return allowed.Contains(url.Host, StringComparer.OrdinalIgnoreCase);
    }
    private readonly string file;
    private readonly IHttpClientFactory http;
    private readonly ILogger<ModelSettings> log;
    private readonly Lock gate = new();
    private LlmOptions current;
    private IChatClient? client;
    private bool saved;
    private bool enabled;
    private CancellationTokenSource answers = new();

    public const string HttpClientName = "model-settings";

    public ModelSettings(IOptions<LlmOptions> options, IHostEnvironment env, IHttpClientFactory http, ILogger<ModelSettings> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(env);
        configured = options.Value;
        file = Path.GetFullPath(configured.SettingsFile, env.ContentRootPath);
        this.http = http;
        this.log = log;
        current = configured;
        enabled = configured.IsConfigured;
        Load();
    }

    /// <summary>Closes the model's connections when the service stops.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            client?.Dispose();
            client = null;
            answers.Dispose();
        }
    }

    /// <summary>Whether AI mode is on.</summary>
    public bool Enabled
    {
        get { lock (gate) return enabled; }
    }

    /// <summary>Cancelled when AI mode is switched off, so running answers stop at once.</summary>
    public CancellationToken AnswersToken
    {
        get { lock (gate) return answers.Token; }
    }

    /// <summary>The settings in use: the <c>Llm</c> settings with the saved change on top.</summary>
    public LlmOptions Current
    {
        get { lock (gate) return current; }
    }

    /// <summary>The model client for <see cref="Current"/>, made on first use. Throws while AI mode is off.</summary>
    public IChatClient Client
    {
        get
        {
            lock (gate)
            {
                if (!enabled)
                {
                    throw new InvalidOperationException("AI mode is off.");
                }
                return client ??= ModelClient.Create(current);
            }
        }
    }

    public ModelSettingsDto Describe()
    {
        lock (gate)
        {
            return ToDto(current, saved, enabled);
        }
    }

    /// <summary>Checks a change, saves it and uses it from the next answer on. While AI mode is off, this switches it on.</summary>
    public ModelSettingsDto Save(ModelSettingsRequest change)
    {
        LlmOptions next = Apply(change);
        IChatClient made = Make(next);
        try
        {
            Write(new StoredModel(next.Provider, next.BaseUrl?.ToString(), next.Model, next.ApiKey, next.IsCloud,
                Enabled: true, IgnoreEnvironmentKey: next.IgnoreEnvironmentKey));
        }
        catch
        {
            made.Dispose();
            throw;
        }
        IChatClient? old;
        lock (gate)
        {
            old = client;
            current = next;
            client = made;
            saved = true;
            enabled = true;
        }
        // Answers still running may use the old client: close its connections once they must have ended.
        if (old is not null)
        {
            _ = Task.Delay(configured.Timeout + TimeSpan.FromSeconds(30)).ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
        }
        return Describe();
    }

    /// <summary>
    /// Switches AI mode off for everyone: stops running answers, closes the model's connections, wipes the saved address,
    /// model and API key from memory and disk, and stays off after a restart. The deployment's own <c>Llm</c> settings
    /// and <c>ANTHROPIC_API_KEY</c> are ignored from now on; an admin switches AI mode on again with a new change.
    /// </summary>
    public ModelSettingsDto Disable()
    {
        Write(new StoredModel("openai", null, "", "", Cloud: false, Enabled: false, IgnoreEnvironmentKey: true));
        IChatClient? old;
        CancellationTokenSource running;
        lock (gate)
        {
            old = client;
            client = null;
            running = answers;
            answers = new CancellationTokenSource();
            current = Blank();
            saved = true;
            enabled = false;
        }
        running.Cancel();
        running.Dispose();
        old?.Dispose();
        return Describe();
    }

    /// <summary>
    /// Writes the settings file, readable by this service only. The old file's bytes are overwritten first, so a replaced
    /// API key does not stay on the disk's free blocks of a simple file system.
    /// </summary>
    private void Write(StoredModel stored)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Scrub(file);
        string temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(stored, Json));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        File.Move(temp, file, overwrite: true);
    }

    private static void Scrub(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }
        using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        f.Write(new byte[f.Length]);
        f.Flush(flushToDisk: true);
    }

    /// <summary>No model: what is used while AI mode is off, and what a change starts from after it was switched off.</summary>
    private LlmOptions Blank() => new()
    {
        Provider = "openai",
        IgnoreEnvironmentKey = true,
        MaxToolRounds = configured.MaxToolRounds,
        MaxOutputTokens = configured.MaxOutputTokens,
        Timeout = configured.Timeout,
        SettingsFile = configured.SettingsFile,
    };

    /// <summary>Asks the model of a change (not saved) for a one-word answer, to see that it is reachable.</summary>
    public async Task<string> TestAsync(ModelSettingsRequest change, CancellationToken ct)
    {
        LlmOptions candidate = Apply(change);
        using IChatClient model = Make(candidate);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        ChatResponse r = await model.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Reply with the single word OK.")],
            new ChatOptions { MaxOutputTokens = 512 }, timeout.Token).ConfigureAwait(false);
        return r.Text.Trim();
    }

    /// <summary>The model names an OpenAI-compatible server offers (<c>GET {BaseUrl}/models</c>), for a change not yet saved.</summary>
    public async Task<IReadOnlyList<string>> ModelsAsync(ModelSettingsRequest change, CancellationToken ct)
    {
        LlmOptions candidate = Apply(change, requireModel: false);
        if (candidate.IsAnthropic)
        {
            return [];
        }
        Uri baseUrl = candidate.BaseUrl ?? new Uri("https://api.openai.com/v1/");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl.ToString().TrimEnd('/') + "/models"));
        if (candidate.ApiKey.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", candidate.ApiKey);
        }
        using HttpClient c = http.CreateClient(HttpClientName);
        using HttpResponseMessage response = await c.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using JsonDocument doc = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return [.. data.EnumerateArray()
            .Where(m => !m.TryGetProperty("capabilities", out JsonElement cap) || !cap.TryGetProperty("tools", out JsonElement tools)
                        || !tools.TryGetProperty("supported", out JsonElement s) || s.ValueKind != JsonValueKind.False)
            .Select(m => m.TryGetProperty("id", out JsonElement id) ? id.GetString() : null)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The settings a change leads to, or the fields to fix.</summary>
    internal LlmOptions Apply(ModelSettingsRequest change, bool requireModel = true)
    {
        ArgumentNullException.ThrowIfNull(change);
        LlmOptions now = Current;
        var errors = new Dictionary<string, string[]>();

        string provider = (change.Provider ?? now.Provider).Trim().ToLowerInvariant();
        if (provider is not ("openai" or "anthropic"))
        {
            errors["provider"] = ["openai or anthropic"];
        }

        Uri? baseUrl = now.BaseUrl;
        if (change.BaseUrl is not null)
        {
            string text = change.BaseUrl.Trim();
            if (text.Length == 0)
            {
                baseUrl = null;
            }
            else if (Uri.TryCreate(text, UriKind.Absolute, out Uri? u) && u.Scheme is "http" or "https")
            {
                if (HostAllowed(u))
                {
                    baseUrl = u;
                }
                else
                {
                    errors["baseUrl"] = [$"the host {u.Host} is not allowed; the server's operator lists model hosts in LLM_ALLOWED_HOSTS"];
                }
            }
            else
            {
                errors["baseUrl"] = ["an http or https address, for example http://localhost:8081/v1"];
            }
        }

        string model = (change.Model ?? now.Model).Trim();
        if (requireModel && provider == "openai" && model.Length == 0)
        {
            errors["model"] = ["the model name the server knows"];
        }

        string apiKey = change.ApiKey is null ? now.ApiKey : change.ApiKey.Trim();
        if (requireModel && apiKey.Length == 0 && !errors.ContainsKey("provider"))
        {
            if (provider == "anthropic" && (now.IgnoreEnvironmentKey || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"))))
            {
                errors["apiKey"] = ["the Claude API key"];
            }
            else if (provider == "openai" && baseUrl is null)
            {
                errors["apiKey"] = ["an API key, or the address of a local server"];
            }
        }
        // The saved key goes only to the address it was saved for: a new address needs the key again.
        if (change.ApiKey is null && now.ApiKey.Length > 0 && !SameServer(now, provider, baseUrl))
        {
            errors["apiKey"] = ["enter the API key again for a new provider or address"];
        }

        if (errors.Count > 0)
        {
            throw new ModelSettingsException(errors);
        }
        return new LlmOptions
        {
            Provider = provider,
            BaseUrl = baseUrl,
            Model = model,
            ApiKey = apiKey,
            Cloud = change.Cloud ?? (change.Provider is null && change.BaseUrl is null ? now.Cloud : null),
            IgnoreEnvironmentKey = now.IgnoreEnvironmentKey,
            MaxToolRounds = configured.MaxToolRounds,
            MaxOutputTokens = configured.MaxOutputTokens,
            Timeout = configured.Timeout,
            SettingsFile = configured.SettingsFile,
        };
    }

    private static bool SameServer(LlmOptions now, string provider, Uri? baseUrl) =>
        string.Equals(now.Provider, provider, StringComparison.OrdinalIgnoreCase)
        && Uri.Compare(now.BaseUrl, baseUrl, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    private static IChatClient Make(LlmOptions o)
    {
        try
        {
            return ModelClient.Create(o);
        }
        catch (InvalidOperationException e)
        {
            throw new ModelSettingsException(new() { ["provider"] = [e.Message] });
        }
    }

    private static ModelSettingsDto ToDto(LlmOptions o, bool saved, bool enabled) => new(
        enabled, o.IsAnthropic ? "anthropic" : "openai", o.BaseUrl?.ToString(), o.ResolvedModel, o.IsCloud,
        o.ApiKey.Length > 0, o.ApiKey.Length >= 8 ? "…" + o.ApiKey[^4..] : null, saved);

    private void Load()
    {
        if (!File.Exists(file))
        {
            return;
        }
        try
        {
            StoredModel? s = JsonSerializer.Deserialize<StoredModel>(File.ReadAllText(file), Json);
            if (s is null)
            {
                return;
            }
            saved = true;
            if (!s.Enabled)
            {
                current = Blank();
                enabled = false;
                return;
            }
            current = new LlmOptions
            {
                Provider = s.Provider,
                BaseUrl = string.IsNullOrEmpty(s.BaseUrl) ? null : new Uri(s.BaseUrl),
                Model = s.Model,
                ApiKey = s.ApiKey,
                Cloud = s.Cloud,
                IgnoreEnvironmentKey = s.IgnoreEnvironmentKey,
                MaxToolRounds = configured.MaxToolRounds,
                MaxOutputTokens = configured.MaxOutputTokens,
                Timeout = configured.Timeout,
                SettingsFile = configured.SettingsFile,
            };
            enabled = current.IsConfigured;
        }
        catch (Exception e) when (e is JsonException or IOException or UriFormatException or NotSupportedException)
        {
            SettingsFileUnreadable(log, file, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The model settings file {File} could not be read; the Llm settings are used")]
    private static partial void SettingsFileUnreadable(ILogger logger, string file, Exception error);
}

/// <summary>The one <see cref="IChatClient"/> of the service: whichever model <see cref="ModelSettings"/> holds now.</summary>
internal sealed class CurrentModel(ModelSettings settings) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        settings.Client.GetResponseAsync(messages, options, cancellationToken);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        settings.Client.GetStreamingResponseAsync(messages, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) => settings.Client.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        // The clients belong to ModelSettings, which lives as long as the service.
    }
}

/// <summary>Who may change the model: the admin role of <see cref="KeycloakOptions.RolesClient"/>.</summary>
internal static class Admin
{
    public const string Policy = "admin";

    public static bool Is(System.Security.Claims.ClaimsPrincipal user, KeycloakOptions k)
    {
        string? access = user.FindFirst("resource_access")?.Value;
        if (string.IsNullOrEmpty(access))
        {
            return false;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(access);
            return doc.RootElement.TryGetProperty(k.RolesClient, out JsonElement c)
                   && c.TryGetProperty("roles", out JsonElement roles) && roles.ValueKind == JsonValueKind.Array
                   && roles.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.String && r.GetString() == k.AdminRole);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
