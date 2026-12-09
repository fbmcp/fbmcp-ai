// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using Fbmcp.Assist.Auth;
using Fbmcp.Assist.Llm;
using Fbmcp.Assist.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Net.Http.Headers;

namespace Fbmcp.Assist.Chat;

/// <summary>One message of the conversation. daph keeps the conversation and sends it whole each time.</summary>
internal sealed record ChatTurn(string Role, string Content);

/// <summary>
/// A tile of the user's current dashboard, so the model knows what is already there. <c>Scope</c> is what it reads,
/// for example "timeline · atm-errors · last_7d" (missing from older daph versions).
/// </summary>
internal sealed record DashboardTileContext(string Title, string Kind, string? Scope = null);

internal sealed record DashboardContext(string Title, IReadOnlyList<DashboardTileContext> Tiles);

/// <summary>A question. <c>ConversationId</c> stays the same for one conversation in daph; the model's server may route and cache by it.</summary>
internal sealed record ChatRequest(IReadOnlyList<ChatTurn>? Messages, DashboardContext? Dashboard, string? ConversationId = null);

/// <summary>
/// What daph shows about the model: whether AI mode is on, its name, whether questions leave this installation, and the
/// host they go to (for example <c>opencode.ai</c>). While AI mode is off, only <c>Enabled</c> means something.
/// </summary>
internal sealed record InfoDto(bool Enabled, string Provider, string Model, bool Cloud, int MaxToolRounds, string Host);

/// <summary>The API daph calls (docs/api.md).</summary>
internal static partial class ChatEndpoints
{
    public const int MaxMessages = 40;
    public const int MaxMessageChars = 8000;

    public static void Map(WebApplication app)
    {
        app.MapGet("/v1/info", (ModelSettings settings) =>
        {
            LlmOptions o = settings.Current;
            return settings.Enabled
                ? TypedResults.Ok(new InfoDto(true, o.IsAnthropic ? "anthropic" : "openai", o.ResolvedModel, o.IsCloud, o.MaxToolRounds, o.Host))
                : TypedResults.Ok(new InfoDto(false, "", "", false, o.MaxToolRounds, ""));
        }).RequireAuthorization().RequireCors(Cors.Portal);

        app.MapPost("/v1/chat", ChatAsync).RequireAuthorization().RequireCors(Cors.Portal).RequireRateLimiting(ChatRateLimit.Policy);
    }

    /// <summary>Checks the request; null when it is good.</summary>
    internal static Dictionary<string, string[]>? Validate(ChatRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        IReadOnlyList<ChatTurn> messages = body.Messages ?? [];
        if (messages.Count is 0 or > MaxMessages)
        {
            errors["messages"] = [$"1-{MaxMessages} messages"];
        }
        else if (messages[^1].Role != "user")
        {
            errors["messages"] = ["the last message is the user's"];
        }
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].Role is not ("user" or "assistant")) errors[$"messages[{i}].role"] = ["user or assistant"];
            if (string.IsNullOrWhiteSpace(messages[i].Content) || messages[i].Content.Length > MaxMessageChars)
            {
                errors[$"messages[{i}].content"] = [$"1-{MaxMessageChars} characters"];
            }
        }
        if (body.ConversationId is { } id && (id.Length is 0 or > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            errors["conversationId"] = ["1-64 letters, digits, - or _"];
        }
        return errors.Count == 0 ? null : errors;
    }

    private static async Task ChatAsync(
        ChatRequest body, HttpContext http, IChatClient model, IQueryTools queryTools, TileChecker checker,
        ModelSettings settings, TimeProvider clock, ILoggerFactory logs)
    {
        if (Validate(body) is { } errors)
        {
            await TypedResults.ValidationProblem(errors).ExecuteAsync(http).ConfigureAwait(false);
            return;
        }
        if (!settings.Enabled)
        {
            await TypedResults.Problem(Off, statusCode: StatusCodes.Status409Conflict).ExecuteAsync(http).ConfigureAwait(false);
            return;
        }
        string subject = http.Request.Headers[HeaderNames.Authorization].ToString()["Bearer ".Length..].Trim();
        LlmOptions o = settings.Current;
        ILogger log = logs.CreateLogger("Fbmcp.Assist.Chat");

        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.Headers["X-Accel-Buffering"] = "no";
        await http.Response.StartAsync(http.RequestAborted).ConfigureAwait(false);

        // Switching AI mode off stops this answer too.
        CancellationToken off = settings.AnswersToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, off);
        timeout.CancelAfter(o.Timeout);
        CancellationToken ct = timeout.Token;
        using var turn = new AssistTurn(http.Response, subject);
        using IDisposable session = ModelSession.Use("fbmcp-assist-" + (body.ConversationId ?? Guid.NewGuid().ToString("N")));
        try
        {
            await using ToolSet data = await queryTools.OpenAsync(turn, ct).ConfigureAwait(false);
            List<AITool> tools = [.. data.Tools, new ProposeTileFunction(checker, turn)];

            List<ChatMessage> messages = [new(ChatRole.System, Prompt.Build(clock.GetUtcNow(), body.Dashboard, o.MaxToolRounds))];
            messages.AddRange(body.Messages!.Select(m => new ChatMessage(m.Role == "user" ? ChatRole.User : ChatRole.Assistant, m.Content)));

            // Every model call of this answer, the retry's included, counts against one budget: MaxToolRounds.
            using var counted = new CountingChatClient(model);
            using var loop = new FunctionInvokingChatClient(counted, logs)
            {
                MaximumIterationsPerRequest = o.MaxToolRounds,
                MaximumConsecutiveErrorsPerRequest = 2,
                IncludeDetailedErrors = true,
            };
            var options = new ChatOptions { Tools = tools, MaxOutputTokens = o.MaxOutputTokens, ToolMode = ChatToolMode.Auto };
            var answer = new StringBuilder();
            var lastRound = new StringBuilder(); // the text after the last tool call
            bool toolSinceText = false;
            var finishes = new List<string>(); // how each model call ended: stop, length, tool_calls, ...

            // One run of the model loop: tool rounds, then the answer, streamed to daph as it comes.
            async Task<List<ChatResponseUpdate>> RunAsync()
            {
                var updates = new List<ChatResponseUpdate>();
                counted.StartRun(loop.MaximumIterationsPerRequest);
                await foreach (ChatResponseUpdate update in loop.GetStreamingResponseAsync(messages, options, ct).ConfigureAwait(false))
                {
                    updates.Add(update);
                    if (update.FinishReason is { } finish) finishes.Add(finish.Value);
                    if (update.Contents.Any(c => c is FunctionCallContent or FunctionResultContent))
                    {
                        toolSinceText = true;
                        lastRound.Clear();
                    }
                    if (update.Text is { Length: > 0 } text)
                    {
                        // Text of a later model round is a new paragraph, not the end of the last sentence.
                        if (answer.Length > 0 && toolSinceText)
                        {
                            text = "\n\n" + text.TrimStart();
                        }
                        toolSinceText = false;
                        answer.Append(text);
                        lastRound.Append(text);
                        await turn.TextAsync(text, ct).ConfigureAwait(false);
                    }
                }
                return updates;
            }

            List<ChatResponseUpdate> first = await RunAsync().ConfigureAwait(false);
            int left = o.MaxToolRounds - counted.Calls;
            if (left > 0 && ((turn.Tiles == 0 && !HasAnswer(answer.ToString())) || IsPlanOnly(lastRound.ToString())))
            {
                // Models sometimes end with nothing, with only copies of daph's notes (which daph hides), or with only
                // what they were about to do ("I'll compare totals with the previous week ..."): the user would see no
                // answer. Ask once more, with what the model already read. The retry gets only the model calls the
                // first run left over, so a question never costs more than MaxToolRounds calls.
                messages.AddMessages(first);
                messages.Add(new ChatMessage(ChatRole.User, Nudge));
                loop.MaximumIterationsPerRequest = left;
                toolSinceText = true;
                await RunAsync().ConfigureAwait(false);
            }
            if (turn.Tiles == 0 && !HasAnswer(answer.ToString()))
            {
                // No prompts or tool results here: only how the calls went, to tell why the user saw no answer.
                NoAnswer(log, counted.Calls, o.MaxToolRounds, o.MaxOutputTokens, answer.Length, string.Join(',', finishes));
                if (finishes.Contains("length"))
                {
                    // Say why, instead of daph's "ended without an answer": the model used its whole output limit, which a
                    // model that thinks first (a reasoning model) spends before it writes.
                    await turn.ErrorAsync(OutOfTokens(o.MaxOutputTokens), ct).ConfigureAwait(false);
                }
            }
            await turn.DoneAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // daph closed the stream (the user stopped the answer). Nothing more to send.
        }
        catch (Exception) when (off.IsCancellationRequested)
        {
            await turn.ErrorAsync(Off, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or TokenExchangeException or HttpRequestException or InvalidOperationException
                                      or ModelContextProtocol.McpException or System.ClientModel.ClientResultException or Anthropic.Exceptions.AnthropicException)
        {
            AnswerFailed(log, e);
            await turn.ErrorAsync(Explain(e), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Counts the calls to the model of one answer, so a retry stays within the answer's budget.</summary>
    private sealed class CountingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        private int runCalls;
        private int runRounds;

        public int Calls { get; private set; }

        /// <summary>
        /// Starts a run of the loop that may make <paramref name="rounds"/> rounds of tool calls. Its call after the last
        /// round is the one that must write the answer, so it gets no tools: a model that keeps calling tools there would
        /// end the answer with nothing.
        /// </summary>
        public void StartRun(int rounds)
        {
            runCalls = 0;
            runRounds = rounds;
        }

        private ChatOptions? Next(ChatOptions? options)
        {
            Calls++;
            if (++runCalls <= runRounds || options is null)
            {
                return options;
            }
            ChatOptions last = options.Clone();
            last.Tools = null;
            last.ToolMode = ChatToolMode.None;
            return last;
        }

        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            return base.GetResponseAsync(messages, Next(options), cancellationToken);
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            return base.GetStreamingResponseAsync(messages, Next(options), cancellationToken);
        }
    }

    /// <summary>What daph shows when AI mode is off.</summary>
    internal const string Off = "AI mode is off. An admin can switch it on in Settings > AI model.";

    /// <summary>What daph shows when the model used all its output tokens before it wrote an answer.</summary>
    internal static string OutOfTokens(int limit) =>
        $"The model ran out of output tokens ({limit}) before it wrote an answer, most likely while thinking. " +
        "Ask a narrower question, or an admin can raise Llm:MaxOutputTokens (LLM_MAX_OUTPUT_TOKENS) or choose another model.";

    /// <summary>Sent to the model, once, when its answer showed the user nothing.</summary>
    internal const string Nudge =
        "(From the portal, not the user.) Your last reply showed the user no answer: no tile and no finding, or only " +
        "what you were about to do. Do it now and answer my last question, with the data you already read. If it asks for charts, a dashboard or an overview, call propose_tile once per " +
        "tile, in this turn, then write the answer. Do not write [Data read: ...] or [Tiles shown: ...] notes.";

    /// <summary>
    /// True when the answer has text the user sees: daph hides the notes it adds to earlier answers
    /// (<c>[Data read: ...]</c>, <c>[Tiles shown: ...]</c>) and the <c>Follow-up:</c> lines (shown as buttons).
    /// </summary>
    internal static bool HasAnswer(string text) =>
        text.Split('\n').Any(line =>
        {
            string l = line.Trim();
            return l.Length > 0
                && !l.StartsWith("[Data read:", StringComparison.OrdinalIgnoreCase)
                && !l.StartsWith("[Tiles shown:", StringComparison.OrdinalIgnoreCase)
                && !FollowUp().IsMatch(l)
                && !IsPlanLine(l);
        });

    /// <summary>
    /// True when the text has lines, but every line the user sees only says what the model is about to do
    /// ("I'll check ...", "Let me ..."). A model that ends its turn on such text stopped before answering.
    /// </summary>
    internal static bool IsPlanOnly(string text) =>
        text.Split('\n').Select(l => l.Trim()).Any(IsPlanLine) && !HasAnswer(text);

    /// <summary>A line that announces work instead of reporting a finding. A finding is in bold, so bold lines never are.</summary>
    private static bool IsPlanLine(string line) => !line.Contains("**", StringComparison.Ordinal) && Plan().IsMatch(line);

    [System.Text.RegularExpressions.GeneratedRegex(
        @"^(?:I['’]ll|I will|I['’]m going to|I am going to|I['’]m now|Let me|Let['’]s|Next,? I|Now,? I|First,? I|Then,? I|I need to|I['’]m (?:checking|looking|reading|counting|building|going))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Plan();

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:[-*>]\s*)?\**follow[- ]up\**:", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FollowUp();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer had no text: {Calls} model calls (budget {Rounds}), max output {MaxOutput} tokens, {Chars} characters of text, calls ended: {Finishes}")]
    private static partial void NoAnswer(ILogger logger, int calls, int rounds, int maxOutput, int chars, string finishes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer failed")]
    private static partial void AnswerFailed(ILogger logger, Exception error);

    /// <summary>A message for the user. It never holds prompts, tokens or tool results.</summary>
    internal static string Explain(Exception e) => e switch
    {
        OperationCanceledException => "The answer took too long and was stopped. Ask a narrower question.",
        TokenExchangeException t => t.Message,
        ModelContextProtocol.McpException => "The data tools (fbmcp-query) did not answer.",
        HttpRequestException { StatusCode: { } s } => $"A service answered with {(int)s}.",
        HttpRequestException => "A service could not be reached (the model, fbmcp-query or fbmcp-c).",
        _ => "The model did not answer.",
    };
}
