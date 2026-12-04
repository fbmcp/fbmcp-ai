// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Llm;

/// <summary>The model settings an admin changes in daph (GET/PUT /v1/settings). The API key is never sent back.</summary>
internal sealed record ModelSettingsDto(
    string Provider, string? BaseUrl, string Model, bool Cloud, bool ApiKeySet, string? ApiKeyHint, bool Saved);

/// <summary>
/// A change of the model settings. <see cref="ApiKey"/>: null keeps the saved key, "" removes it, any other value
/// replaces it.
/// </summary>
internal sealed record ModelSettingsRequest(string? Provider, string? BaseUrl, string? Model, bool? Cloud, string? ApiKey);

/// <summary>What is written to the settings file.</summary>
internal sealed record StoredModel(string Provider, string? BaseUrl, string Model, string ApiKey, bool Cloud);

/// <summary>A change that cannot be used, with the fields to fix.</summary>
internal sealed class ModelSettingsException(Dictionary<string, string[]> errors) : Exception("The model settings are not valid.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// The model in use. It starts from the <c>Llm</c> settings; an admin's change in daph is saved to
/// <see cref="LlmOptions.SettingsFile"/> and wins over them, also after a restart. A change takes effect at once:
/// answers already running finish with the model they started with.
/// </summary>
internal sealed partial class ModelSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly LlmOptions configured;
    private readonly string file;
    private readonly IHttpClientFactory http;
    private readonly ILogger<ModelSettings> log;
    private readonly Lock gate = new();
    private LlmOptions current;
    private IChatClient? client;
    private bool saved;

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
        Load();
    }

    /// <summary>The settings in use: the <c>Llm</c> settings with the saved change on top.</summary>
    public LlmOptions Current
    {
        get { lock (gate) return current; }
    }

    /// <summary>The model client for <see cref="Current"/>, made on first use.</summary>
    public IChatClient Client
    {
        get
        {
            lock (gate)
            {
                return client ??= ModelClient.Create(current);
            }
        }
    }

    public ModelSettingsDto Describe()
    {
        lock (gate)
        {
            return ToDto(current, saved);
        }
    }

    /// <summary>Checks a change, saves it and uses it from the next answer on.</summary>
    public ModelSettingsDto Save(ModelSettingsRequest change)
    {
        LlmOptions next = Apply(change);
        IChatClient made = Make(next);
        var stored = new StoredModel(next.Provider, next.BaseUrl?.ToString(), next.Model, next.ApiKey, next.IsCloud);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(stored, Json));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        File.Move(temp, file, overwrite: true);
        lock (gate)
        {
            current = next;
            client = made;
            saved = true;
            return ToDto(current, saved);
        }
    }

    /// <summary>Asks the model of a change (not saved) for a one-word answer, to see that it is reachable.</summary>
    public async Task<string> TestAsync(ModelSettingsRequest change, CancellationToken ct)
    {
        LlmOptions candidate = Apply(change);
        IChatClient model = Make(candidate);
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
                baseUrl = u;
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

    private static ModelSettingsDto ToDto(LlmOptions o, bool saved) => new(
        o.IsAnthropic ? "anthropic" : "openai", o.BaseUrl?.ToString(), o.ResolvedModel, o.IsCloud,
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
            current = new LlmOptions
            {
                Provider = s.Provider,
                BaseUrl = string.IsNullOrEmpty(s.BaseUrl) ? null : new Uri(s.BaseUrl),
                Model = s.Model,
                ApiKey = s.ApiKey,
                Cloud = s.Cloud,
                MaxToolRounds = configured.MaxToolRounds,
                MaxOutputTokens = configured.MaxOutputTokens,
                Timeout = configured.Timeout,
                SettingsFile = configured.SettingsFile,
            };
            saved = true;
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
