// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Keys;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Llm;

/// <summary>
/// The model settings an admin changes in daph (GET/PUT/DELETE /v1/settings). The API key is never sent back.
/// <c>Enabled</c> is false while AI mode is off: no model is set up, or an admin switched it off.
/// </summary>
/// <remarks><c>Profile</c> is what an admin chose ("" for automatic); <c>ResolvedProfile</c> is the one in use.</remarks>
internal sealed record ModelSettingsDto(
    bool Enabled, string? BaseUrl, string Model, bool Cloud, bool ApiKeySet, string? ApiKeyHint, bool Saved,
    string Profile = "", string ResolvedProfile = "medium", string Options = "");

/// <summary>
/// A change of the model settings. <see cref="ApiKey"/>: null keeps the saved key, "" removes it, any other value
/// replaces it.
/// </summary>
/// <remarks><see cref="Profile"/>: null keeps the saved one, "" chooses automatically, else small, medium or large.
/// <see cref="Options"/>: null keeps the saved ones, "" sends none.</remarks>
internal sealed record ModelSettingsRequest(string? BaseUrl, string? Model, bool? Cloud, string? ApiKey, string? Profile = null, string? Options = null);

/// <summary>
/// What is saved. <c>Enabled</c> false: AI mode was switched off; there is then no address, model or key.
/// </summary>
internal sealed record StoredModel(string? BaseUrl, string Model, string ApiKey, bool? Cloud, bool Enabled = true, string Profile = "", string Options = "")
{
    /// <summary>AI mode switched off.</summary>
    public static readonly StoredModel Off = new(null, "", "", Cloud: false, Enabled: false);
}

/// <summary>One step of a model check: what was tried, whether it worked, what happened, and how long it took.</summary>
internal sealed record ModelCheckStep(string Id, string Label, bool Ok, string Detail, double Seconds);

/// <summary>A model check: its steps and the profile it suggests ("" when the model does not fit).</summary>
internal sealed record ModelCheck(IReadOnlyList<ModelCheckStep> Steps, string SuggestedProfile, string Summary);

/// <summary>A change that cannot be used, with the fields to fix.</summary>
internal sealed class ModelSettingsException(Dictionary<string, string[]> errors) : Exception("The model settings are not valid.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// The model in use, and whether AI mode is on. It starts from the <c>Llm</c> settings: AI mode is on only when they set
/// up a model (<see cref="LlmOptions.IsConfigured"/>). An admin's change in daph is kept in the key service
/// (<see cref="ISavedModel"/>) and wins over them, also after a restart. A change takes effect at once:
/// answers already running finish with the model they started with. Switching off (<see cref="Disable"/>) is different:
/// it stops running answers, closes the model's connections and wipes the saved key.
/// </summary>
internal sealed partial class ModelSettings : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly LlmOptions configured;


    /// <summary>The address in the service's own settings. Only that one may be inside the installation.</summary>
    private Uri[] Deployed => configured.BaseUrl is { } url ? [url] : [];

    private readonly ISavedModel store;
    private readonly string file;
    private readonly IHttpClientFactory http;
    private readonly SemaphoreSlim changing = new(1);
    private readonly ILogger<ModelSettings> log;
    private readonly Lock gate = new();
    private LlmOptions current;
    private IChatClient? client;
    private bool saved;
    private bool enabled;
    private bool loaded;
    private CancellationTokenSource answers = new();

    public const string HttpClientName = "model-settings";

    public ModelSettings(IOptions<LlmOptions> options, ISavedModel store, IHostEnvironment env, IHttpClientFactory http, ILogger<ModelSettings> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(env);
        configured = options.Value;
        this.store = store;
        file = Path.GetFullPath(configured.SettingsFile, env.ContentRootPath);
        this.http = http;
        this.log = log;
        current = Blank();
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
        changing.Dispose();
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
                return client ??= ModelClient.Create(current, Deployed);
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
    public async Task<ModelSettingsDto> SaveAsync(ModelSettingsRequest change, CancellationToken ct)
    {
        await changing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            LlmOptions next = Apply(change);
            IChatClient made = Make(next);
            try
            {
                await WriteAsync(new StoredModel(next.BaseUrl?.ToString(), next.Model, next.ApiKey, next.Cloud, Profile: next.Profile, Options: next.Options), ct).ConfigureAwait(false);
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
                loaded = true;
            }
            // Answers still running may use the old client: close its connections once they must have ended.
            if (old is not null)
            {
                _ = Task.Delay(configured.Timeout + TimeSpan.FromSeconds(30), CancellationToken.None).ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
            }
            return Describe();
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Switches AI mode off for everyone: stops running answers, closes the model's connections, wipes the saved address,
    /// model and API key, and stays off after a restart. The deployment's own <c>Llm</c> settings
    /// are ignored from now on; an admin switches AI mode on again with a new change.
    /// </summary>
    /// <exception cref="KeysUnavailableException">It is off, but the saved key could not be wiped.</exception>
    public async Task<ModelSettingsDto> DisableAsync()
    {
        // Not the caller's token: whoever leaves the page still wants it off.
        await changing.WaitAsync().ConfigureAwait(false);
        try
        {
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
                loaded = true;
            }
            await running.CancelAsync().ConfigureAwait(false);
            running.Dispose();
            old?.Dispose();
            await WriteAsync(StoredModel.Off, CancellationToken.None).ConfigureAwait(false);
            return Describe();
        }
        finally
        {
            changing.Release();
        }
    }

    private async Task WriteAsync(StoredModel stored, CancellationToken ct)
    {
        await store.WriteAsync(JsonSerializer.Serialize(stored, Json), ct).ConfigureAwait(false);
        RemoveFile();
    }

    /// <summary>
    /// Removes the file that held the settings with the API key as plain text. Its bytes are overwritten first, so the key
    /// does not stay on the free blocks of a simple file system.
    /// </summary>
    private void RemoveFile()
    {
        if (!File.Exists(file))
        {
            return;
        }
        using (var f = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            f.Write(new byte[f.Length]);
            f.Flush(flushToDisk: true);
        }
        File.Delete(file);
    }

    /// <summary>No model: what is used while AI mode is off, and what a change starts from after it was switched off.</summary>
    private LlmOptions Blank() => new()
    {
        MaxToolRounds = configured.MaxToolRounds,
        MaxOutputTokens = configured.MaxOutputTokens,
        Timeout = configured.Timeout,
        SettingsFile = configured.SettingsFile,
        DailyTokensPerUser = configured.DailyTokensPerUser,
        TokensPerAnswer = configured.TokensPerAnswer,
    };

    /// <summary>Asks the model of a change (not saved) for a one-word answer, to see that it is reachable.</summary>
    public async Task<string> TestAsync(LlmOptions candidate, TokenMeter meter, CancellationToken ct)
    {
        using var model = new MeteredModel(Make(candidate), meter);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        ChatResponse r = await model.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Reply with the single word OK.")],
            new ChatOptions { MaxOutputTokens = 512 }, timeout.Token).ConfigureAwait(false);
        return r.Text.Trim();
    }

    /// <summary>
    /// Checks how well the model of a change (not saved) fits the assistant: it answers, it calls a tool with the right
    /// arguments, it uses the tool's result, and it writes the finding first. Uses no data: the tool is a stand-in.
    /// </summary>
    public async Task<ModelCheck> CheckAsync(LlmOptions candidate, TokenMeter meter, CancellationToken ct)
    {
        using var model = new MeteredModel(Make(candidate), meter);
        var steps = new List<ModelCheckStep>();
        AIFunction tool = AIFunctionFactory.Create(
            (string workflow, string range) => "{\"workflow\":\"" + workflow + "\",\"range\":\"" + range + "\",\"matched\":1204,\"before\":1075}",
            "count_matches", "Counts the matches of one workflow in a range (last_7d, last_30d, today).");
        var options = new ChatOptions { Tools = [tool], ToolMode = ChatToolMode.Auto, MaxOutputTokens = 1024 };
        List<ChatMessage> messages =
        [
            new(ChatRole.System, "You answer questions about data. Read numbers only with the tools. Start the answer with the finding in bold, then one short sentence."),
            new(ChatRole.User, "How many matches did the workflow atm-errors have in the last 7 days, compared with the 7 days before?"),
        ];

        // 1. A tool call with the right arguments.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        ChatResponse first;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            first = await model.GetResponseAsync(messages, options, timeout.Token).ConfigureAwait(false);
        }
        double firstSeconds = watch.Elapsed.TotalSeconds;
        FunctionCallContent? call = first.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().FirstOrDefault();
        bool called = call is { Name: "count_matches" };
        string? workflow = call?.Arguments?.TryGetValue("workflow", out object? w) == true ? w?.ToString() : null;
        string? range = call?.Arguments?.TryGetValue("range", out object? r) == true ? r?.ToString() : null;
        bool rightArgs = called && workflow == "atm-errors" && range?.Contains("7d", StringComparison.Ordinal) == true;
        steps.Add(new ModelCheckStep("tools", "Calls a tool", called,
            called ? $"It called count_matches in {firstSeconds:0.0} s." : "It answered without calling the tool: it cannot read data.", firstSeconds));
        steps.Add(new ModelCheckStep("arguments", "Gives the right arguments", rightArgs,
            rightArgs ? "workflow atm-errors, range last_7d." : called ? $"It sent workflow \"{workflow}\" and range \"{range}\"." : "No tool call to check.", 0));

        // 2. The answer uses the tool's result and puts the finding first.
        bool usedResult = false, findingFirst = false;
        double secondSeconds = 0;
        if (called)
        {
            messages.AddRange(first.Messages);
            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call!.CallId, "{\"workflow\":\"atm-errors\",\"range\":\"last_7d\",\"matched\":1204,\"before\":1075}")]));
            watch.Restart();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            ChatResponse second = await model.GetResponseAsync(messages, new ChatOptions { ToolMode = ChatToolMode.None, MaxOutputTokens = 1024 }, timeout.Token).ConfigureAwait(false);
            secondSeconds = watch.Elapsed.TotalSeconds;
            string text = second.Text.Trim();
            usedResult = text.Contains("1,204", StringComparison.Ordinal) || text.Contains("1204", StringComparison.Ordinal) || text.Contains("1.204", StringComparison.Ordinal);
            findingFirst = text.StartsWith("**", StringComparison.Ordinal);
        }
        steps.Add(new ModelCheckStep("result", "Uses the numbers it read", usedResult,
            usedResult ? $"It wrote 1,204 in {secondSeconds:0.0} s." : called ? "Its answer did not have the number the tool gave." : "No result to use.", secondSeconds));
        steps.Add(new ModelCheckStep("format", "Writes the finding first", findingFirst,
            findingFirst ? "The answer starts with the finding in bold." : "The answer does not start with a bold finding.", 0));

        string suggested = SuggestProfile(candidate.IsCloud, steps, firstSeconds + secondSeconds);
        return new ModelCheck(steps, suggested, suggested switch
        {
            "" => "This model cannot read data with tools: choose another one.",
            "small" => "It works with short prompts and one tool at a time: use the small profile.",
            "medium" => "It handles the full rules: use the medium profile.",
            _ => "It handles everything at once: use the large profile.",
        });
    }

    /// <summary>
    /// The profile a check suggests: none when the model calls no tool; small when it misses a step or is slow; large for a
    /// cloud model that passed; medium for a local one that passed.
    /// </summary>
    internal static string SuggestProfile(bool cloud, IReadOnlyList<ModelCheckStep> steps, double seconds)
    {
        if (!steps.Any(s => s.Id == "tools" && s.Ok)) return "";
        if (steps.Any(s => !s.Ok) || seconds > 30) return "small";
        return cloud ? "large" : "medium";
    }

    /// <summary>The model names an OpenAI-compatible server offers (<c>GET {BaseUrl}/models</c>), for a change not yet saved.</summary>
    public async Task<IReadOnlyList<string>> ModelsAsync(ModelSettingsRequest change, CancellationToken ct)
    {
        LlmOptions candidate = Apply(change, requireModel: false);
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
        lock (gate)
        {
            if (!loaded && change.ApiKey is null)
            {
                errors["apiKey"] = ["the saved key cannot be read now; try again in a minute, or enter it again"];
            }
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
                if (u.UserInfo.Length > 0)
                {
                    errors["baseUrl"] = ["an address without a name or password in it; the key has its own field"];
                }
                else if (OutsideServers.IsServiceName(u) && !OutsideServers.IsSame(u, configured.BaseUrl))
                {
                    errors["baseUrl"] = ["the full name of a server; a name without a dot means a service inside this installation"];
                }
            }
            else
            {
                errors["baseUrl"] = ["an http or https address, for example https://models.example.com/v1"];
            }
        }

        bool? cloud = change.Cloud ?? (change.BaseUrl is null ? now.Cloud : null);
        if (cloud == false && baseUrl is null && !errors.ContainsKey("baseUrl"))
        {
            // No address means OpenAI: the key and the questions would go there, and nobody would be told.
            errors["baseUrl"] = ["the address of your own server"];
        }

        string model = (change.Model ?? now.Model).Trim();
        if (requireModel && model.Length == 0)
        {
            errors["model"] = ["the model name the server knows"];
        }

        string profile = (change.Profile ?? now.Profile).Trim().ToLowerInvariant();
        if (!ModelProfiles.IsKnown(profile))
        {
            errors["profile"] = ["small, medium or large; empty chooses from where the model runs"];
        }

        string options = (change.Options ?? now.Options).Trim();
        if (ExtraFields.Read(options, out string? wrong) is null)
        {
            errors["options"] = [wrong!];
        }

        string apiKey = change.ApiKey is null ? now.ApiKey : change.ApiKey.Trim();
        if (requireModel && apiKey.Length == 0 && baseUrl is null && !errors.ContainsKey("apiKey"))
        {
            errors["apiKey"] = ["an API key, or the address of a server that needs none"];
        }
        // The saved key goes only to the address it was saved for: a new address needs the key again.
        if (change.ApiKey is null && now.ApiKey.Length > 0 && !OutsideServers.IsSame(now.BaseUrl, baseUrl))
        {
            errors["apiKey"] = ["enter the API key again for a new address"];
        }

        if (errors.Count > 0)
        {
            throw new ModelSettingsException(errors);
        }
        return new LlmOptions
        {
            BaseUrl = baseUrl,
            Model = model,
            ApiKey = apiKey,
            Cloud = cloud,
            Profile = profile,
            Options = options,
            MaxToolRounds = configured.MaxToolRounds,
            MaxOutputTokens = configured.MaxOutputTokens,
            Timeout = configured.Timeout,
            SettingsFile = configured.SettingsFile,
            DailyTokensPerUser = configured.DailyTokensPerUser,
            TokensPerAnswer = configured.TokensPerAnswer,
        };
    }

    private IChatClient Make(LlmOptions o)
    {
        try
        {
            return ModelClient.Create(o, Deployed);
        }
        catch (InvalidOperationException e)
        {
            throw new ModelSettingsException(new() { ["model"] = [e.Message] });
        }
    }

    private static ModelSettingsDto ToDto(LlmOptions o, bool saved, bool enabled) => new(
        enabled, o.BaseUrl?.ToString(), o.Model, o.IsCloud,
        o.ApiKey.Length > 0, o.ApiKey.Length >= 8 ? "…" + o.ApiKey[^4..] : null, saved, o.Profile, o.ResolvedProfile.Name, o.Options);

    /// <summary>Takes over what was saved. Settings of a file go to the key service first, and the file goes away.</summary>
    /// <exception cref="KeysUnavailableException">The key service cannot be asked now.</exception>
    public async Task LoadAsync(CancellationToken ct)
    {
        await changing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (gate)
            {
                if (loaded)
                {
                    // An admin was faster.
                    return;
                }
            }
            string? text = await store.ReadAsync(ct).ConfigureAwait(false);
            StoredModel? stored = Parse(text, "the key service");
            if (text is not null && IsOtherApi(text))
            {
                // Its key must not go to another company's server: nothing of it is kept.
                await WriteAsync(StoredModel.Off, ct).ConfigureAwait(false);
            }
            else if (text is null && File.Exists(file))
            {
                stored = Parse(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false), file);
                if (stored is not null)
                {
                    await WriteAsync(stored, ct).ConfigureAwait(false);
                }
            }
            else if (stored is not null)
            {
                RemoveFile();
            }
            lock (gate)
            {
                saved = stored is not null;
                current = stored is null ? configured : stored.Enabled ? With(stored) : Blank();
                enabled = stored is not { Enabled: false } && current.IsConfigured;
                loaded = true;
            }
        }
        finally
        {
            changing.Release();
        }
    }

    private StoredModel? Parse(string? text, string from)
    {
        if (text is null)
        {
            return null;
        }
        try
        {
            if (IsOtherApi(text))
            {
                LogOtherApi(log, from);
                return StoredModel.Off;
            }
            StoredModel? s = JsonSerializer.Deserialize<StoredModel>(text, Json);
            _ = s?.BaseUrl is { Length: > 0 } url ? new Uri(url) : null;
            if (ExtraFields.Read(s?.Options ?? "", out _) is null)
            {
                throw new JsonException();
            }
            return s;
        }
        catch (Exception e) when (e is JsonException or UriFormatException)
        {
            LogUnreadable(log, from, e.GetType().Name);
            return StoredModel.Off;
        }
    }

    /// <summary>
    /// Settings that name a provider whose API this service does not speak, such as Claude's own. Without this check
    /// their model and key would be used at OpenAI, whose address is the one that needs no setting.
    /// </summary>
    private static bool IsOtherApi(string text)
    {
        try
        {
            return JsonNode.Parse(text) is JsonObject o && o["provider"] is JsonValue p
                && !(p.TryGetValue(out string? name) && string.Equals(name, "openai", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private LlmOptions With(StoredModel s) => new()
    {
        BaseUrl = string.IsNullOrEmpty(s.BaseUrl) ? null : new Uri(s.BaseUrl),
        Model = s.Model,
        ApiKey = s.ApiKey,
        Cloud = s.Cloud,
        Profile = ModelProfiles.IsKnown(s.Profile ?? "") ? s.Profile ?? "" : "",
        Options = s.Options ?? "",
        MaxToolRounds = configured.MaxToolRounds,
        MaxOutputTokens = configured.MaxOutputTokens,
        Timeout = configured.Timeout,
        SettingsFile = configured.SettingsFile,
        DailyTokensPerUser = configured.DailyTokensPerUser,
        TokensPerAnswer = configured.TokensPerAnswer,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "The model settings in {From} are for an API that is not the OpenAI one. They are deleted with their key, and AI mode is off until an admin sets up a model.")]
    private static partial void LogOtherApi(ILogger logger, string from);

    // Only the kind of error: its message can repeat a part of the settings.
    [LoggerMessage(Level = LogLevel.Error, Message = "The model settings in {From} are not readable ({Error}). AI mode is off until an admin saves them again.")]
    private static partial void LogUnreadable(ILogger logger, string from, string error);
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
