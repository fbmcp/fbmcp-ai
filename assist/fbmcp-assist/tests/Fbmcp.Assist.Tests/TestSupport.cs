// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Fbmcp.Auth;

namespace Fbmcp.Assist.Tests;

/// <summary>An HTTP handler that records requests and answers from a function.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, string, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(request);
        Bodies.Add(body);
        (HttpStatusCode status, string text) = answer(request, body);
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

/// <summary>Gives "token-for-{audience}" without fbmcp-a.</summary>
internal sealed class FakeTokens : IAuthTokenService
{
    public Task<string> ForAudienceAsync(string subjectToken, string audience, CancellationToken ct) => Task.FromResult("token-for-" + audience);
}

/// <summary>fbmcp-a, in memory: the signed test tokens are the ones it would check.</summary>
internal sealed class TestAuthApi() : AuthApiClient(
    new HttpClient { BaseAddress = new Uri("http://fbmcp-a.test") },
    new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
    Microsoft.Extensions.Options.Options.Create(new AuthOptions
    {
        ServiceUrl = new Uri("http://fbmcp-a.test"),
        ServiceSecret = "test-secret",
        Audience = "fbmcp-assist",
    }))
{
    public override Task<AuthUser?> IntrospectAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
        {
            return Task.FromResult<AuthUser?>(null);
        }
        JsonWebToken jwt;
        try
        {
            jwt = new JsonWebToken(token);
        }
        catch (ArgumentException)
        {
            return Task.FromResult<AuthUser?>(null);
        }
        if (!jwt.TryGetPayloadValue<string[]>("aud", out string[]? audiences))
        {
            audiences = [jwt.Audiences.FirstOrDefault() ?? ""];
        }
        if (audiences is null || !audiences.Contains("fbmcp-assist", StringComparer.Ordinal))
        {
            return Task.FromResult<AuthUser?>(null);
        }
        string sub = jwt.GetClaim("sub")?.Value ?? "";
        string name = jwt.GetClaim("preferred_username")?.Value is { Length: > 0 } n ? n : sub;
        var roles = new List<string>();
        string access = jwt.GetClaim("resource_access")?.Value ?? "";
        if (access.Length > 0)
        {
            using JsonDocument doc = JsonDocument.Parse(access);
            if (doc.RootElement.TryGetProperty("fbmcp-c", out JsonElement client)
                && client.TryGetProperty("roles", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            {
                roles.AddRange(list.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!));
            }
        }
        return Task.FromResult<AuthUser?>(new AuthUser(sub, name, roles));
    }

    public override Task<AuthUser> MeAsync(string token, CancellationToken ct) =>
        Task.FromResult(new AuthUser("user-1", "elena", ["viewer"]));
}

/// <summary>One data tool, count_matches, that answers with a fixed text.</summary>
internal sealed class FakeQueryTools : IQueryTools
{
    public int Calls { get; private set; }

    /// <summary>What opening the tools throws; null: they open.</summary>
    public Exception? Failure { get; set; }

    /// <summary>The domain each answer asked for.</summary>
    public List<string?> Domains { get; } = [];

    public Task<ToolSet> OpenAsync(AssistTurn turn, string? domain, CancellationToken ct)
    {
        Domains.Add(domain);
        if (Failure is not null) return Task.FromException<ToolSet>(Failure);
        if (domain == "houses")
        {
            AIFunction rents = AIFunctionFactory.Create(() => { Calls++; return """[{"house":"Sea view","tenantName":"Omar","lateRents":[{"dueOn":"2026-11-01","amount":9000}]}]"""; }, "list_tenancies", "Tenants and rents.");
            return Task.FromResult(new ToolSet([new StepFunction(rents, turn)], null));
        }
        AIFunction count = AIFunctionFactory.Create(
            (string workflow, string by, string range) => { Calls++; return $"{{\"range\":\"{range}\",\"rows\":[{{\"terminal\":\"T1\",\"matched\":164}}]}}"; },
            "count_matches", "Counts matches.");
        return Task.FromResult(new ToolSet([new StepFunction(count, turn)], null));
    }
}

/// <summary>
/// A model that plays a script: each call returns the next answer (function calls or text). It records what it was
/// sent, so tests can read the tool results the loop gave back.
/// </summary>
internal sealed class ScriptedModel : IChatClient
{
    public Queue<Func<IList<ChatMessage>, ChatResponseUpdate[]>> Script { get; } = new();
    public List<List<ChatMessage>> Seen { get; } = [];
    public List<int> ToolCounts { get; } = []; // how many tools each call was offered
    public List<ChatOptions?> Options { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Answers.Count > 0 ? Answered(messages, options) : throw Failure;

    /// <summary>What a call that does not stream throws when no answer is scripted.</summary>
    public Exception Failure { get; set; } = new InvalidOperationException("No answer is scripted.");

    /// <summary>Answers to calls that do not stream: the summaries of automatic reports.</summary>
    public Queue<ChatResponse> Answers { get; } = new();

    private Task<ChatResponse> Answered(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        Seen.Add([.. messages]);
        ToolCounts.Add(options?.Tools?.Count ?? 0);
        Options.Add(options);
        return Task.FromResult(Answers.Dequeue());
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        List<ChatMessage> seen = [.. messages];
        Seen.Add(seen);
        ToolCounts.Add(options?.Tools?.Count ?? 0);
        Options.Add(options);
        ChatResponseUpdate[] updates = Script.Count > 0 ? Script.Dequeue()(seen) : [new(ChatRole.Assistant, "(script ended)")];
        foreach (ChatResponseUpdate u in updates)
        {
            await Task.Yield();
            yield return u;
        }
    }

    public static ChatResponseUpdate Call(string id, string name, Dictionary<string, object?> args) =>
        new(ChatRole.Assistant, [new FunctionCallContent(id, name, args)]);

    public static ChatResponseUpdate Say(string text) => new(ChatRole.Assistant, text);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>The service with a scripted model, fake data tools, fake tokens and a fake fbmcp-c.</summary>
public sealed class AssistFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "http://kc.test/realms/fbmcp";
    private static readonly SymmetricSecurityKey Key = new(Encoding.UTF8.GetBytes("fbmcp-assist-tests-signing-key-0123456789abcdef"));

    internal ScriptedModel Model { get; } = new();
    internal FakeQueryTools Query { get; } = new();

    /// <summary>fbmcp-c's tile check. Default: accepts every spec and adds limit 10.</summary>
    internal Func<string, (HttpStatusCode, string)> Check { get; set; } = body => (HttpStatusCode.OK, body.TrimEnd('}') + ",\"limit\":10}");

    internal FakeHandler FbmcpC { get; }

    /// <summary>fbmcp-c's assistant prompts: the installation's notes per vertical. Default: none saved.</summary>
    internal Dictionary<string, string> Notes { get; } = [];

    internal FakeHandler FbmcpCPrompts { get; }

    /// <summary>Where this instance counts tokens; a new file for each test.</summary>
    internal string UsageFile { get; } = Path.Combine(Path.GetTempPath(), $"fbmcp-assist-usage-{Guid.NewGuid():N}.json");

    /// <summary>What fbmcp-c sends with its internal calls; empty: they are off.</summary>
    internal string InternalSecret { get; init; } = "test-internal";

    /// <summary>The daily token limit per user; 0: none.</summary>
    internal long DailyTokens { get; init; }

    /// <summary>The model profile set by the deployment; empty: automatic.</summary>
    internal string Profile { get; init; } = "";

    /// <summary>The model server's <c>GET /models</c>, for the settings page.</summary>
    internal FakeHandler ModelServer { get; } = new((_, _) => (HttpStatusCode.OK,
        """{"data":[{"id":"glm-flash","capabilities":{"tools":{"supported":true}}},{"id":"embed","capabilities":{"tools":{"supported":false}}},{"id":"big"}]}"""));

    /// <summary>Where the user's own houses are read; empty: this installation has none.</summary>
    internal string HousesUrl { get; init; } = "";

    /// <summary>False: the deployment sets up no model, so AI mode starts off.</summary>
    internal bool Configured { get; init; } = true;

    /// <summary>Where this instance keeps the model settings; a new file for each test unless set.</summary>
    internal string SettingsFile { get; init; } = Path.Combine(Path.GetTempPath(), $"fbmcp-assist-{Guid.NewGuid():N}.json");

    public AssistFactory()
    {
        FbmcpC = new FakeHandler((_, body) => Check(body));
        FbmcpCPrompts = new FakeHandler((req, _) =>
        {
            string preset = req.RequestUri!.AbsolutePath.Split('/')[^1];
            return Notes.TryGetValue(preset, out string? text)
                ? (HttpStatusCode.OK, JsonSerializer.Serialize(new { preset, instructions = text }))
                : (HttpStatusCode.OK, JsonSerializer.Serialize(new { preset, instructions = "" }));
        });
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Auth:ServiceUrl", "http://fbmcp-a.test");
        builder.UseSetting("Auth:ServiceSecret", "test-secret");
        builder.UseSetting("Auth:Audience", "fbmcp-assist");
        builder.UseSetting("Query:HousesMcpUrl", HousesUrl);
        builder.UseSetting("Internal:Secret", InternalSecret);
        builder.UseSetting("Llm:Provider", "openai");
        builder.UseSetting("Llm:AllowedHosts", "llm.test, opencode.ai, elsewhere.example");
        if (Configured)
        {
            builder.UseSetting("Llm:BaseUrl", "http://llm.test/v1");
            builder.UseSetting("Llm:Model", "test-model");
        }
        else
        {
            // As fbmcp-docker passes them when no model is set up.
            builder.UseSetting("Llm:BaseUrl", "");
            builder.UseSetting("Llm:Model", "");
            builder.UseSetting("Llm:ApiKey", "");
        }
        builder.UseSetting("Llm:SettingsFile", SettingsFile);
        builder.UseSetting("Llm:UsageFile", UsageFile);
        builder.UseSetting("Llm:DailyTokensPerUser", DailyTokens.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Llm:Profile", Profile);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IChatClient>();
            s.AddSingleton<IChatClient>(Model);
            s.RemoveAll<IQueryTools>();
            s.AddSingleton<IQueryTools>(Query);
            s.RemoveAll<IAuthTokenService>();
            s.AddSingleton<IAuthTokenService, FakeTokens>();
            s.RemoveAll<AuthApiClient>();
            s.AddSingleton<AuthApiClient, TestAuthApi>();
            s.AddHttpClient(TileChecker.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => FbmcpC);
            s.AddHttpClient(PromptStore.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => FbmcpCPrompts);
            s.AddHttpClient(Fbmcp.Assist.Llm.ModelSettings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => ModelServer);
        });
    }

    public HttpClient Admin() => SignedIn("fbmcp-assist", "admin", "viewer");

    public HttpClient SignedIn(string audience = "fbmcp-assist", params string[] roles)
    {
        HttpClient c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity([new Claim("sub", "user-1"), new Claim("preferred_username", "elena")]),
            Claims = new Dictionary<string, object>
            {
                ["resource_access"] = new Dictionary<string, object> { ["fbmcp-c"] = new Dictionary<string, object> { ["roles"] = roles } },
            },
        }));
        return c;
    }
}

/// <summary>Reads a text/event-stream body into (event, data) pairs.</summary>
internal static class Sse
{
    public static List<(string Event, string Data)> Parse(string body) =>
        body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(frame =>
        {
            string[] lines = frame.Split('\n');
            return (lines.First(l => l.StartsWith("event: ", StringComparison.Ordinal))[7..],
                lines.First(l => l.StartsWith("data: ", StringComparison.Ordinal))[6..]);
        }).ToList();
}
