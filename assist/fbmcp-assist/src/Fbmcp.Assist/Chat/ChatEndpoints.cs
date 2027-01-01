// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using Fbmcp.Assist.Llm;
using Fbmcp.Assist.Tools;
using Fbmcp.Auth;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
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

/// <summary>
/// Where the user is in daph: the workspace's vertical (<c>Preset</c>) and name, its workflows, and what the page shows
/// (a range or from/to, filters in words, one item). The vertical picks the prompt module and the installation's notes.
/// </summary>
internal sealed record ScopeContext(
    string? Preset = null, string? Workspace = null, IReadOnlyList<string>? Workflows = null, string? Range = null,
    string? From = null, string? To = null, string? Filters = null, string? Entity = null);

/// <summary>The report section to write (mode "section"): the report's title, the heading, its question and the other headings.</summary>
internal sealed record SectionRequest(string? ReportTitle, string? Heading, string? Ask, IReadOnlyList<string>? Others = null);

/// <summary>
/// A question. <c>ConversationId</c> stays the same for one conversation in daph; the model's server may route and cache
/// by it. <c>Mode</c> is chat (default), outline, section or rewrite (<see cref="ChatModes"/>).
/// </summary>
internal sealed record ChatRequest(
    IReadOnlyList<ChatTurn>? Messages, DashboardContext? Dashboard, string? ConversationId = null, ScopeContext? Scope = null,
    string? Mode = null, SectionRequest? Section = null);

/// <summary>A vertical as daph's Administration > AI prompts shows it: the shipped module (read-only) and starter questions.</summary>
internal sealed record VerticalDto(string Preset, string Title, string Module, IReadOnlyList<string> Starters);

/// <summary>
/// What daph shows about the model: whether AI mode is on, its name, whether questions leave this installation, and the
/// host they go to (for example <c>opencode.ai</c>). While AI mode is off, only <c>Enabled</c> means something.
/// </summary>
/// <remarks>
/// <c>Houses</c>: questions about the user's own houses can be asked (scope preset <c>houses</c>).
/// <c>Profile</c> is the model profile in use (small, medium, large); <c>DailyTokens</c> each user's daily limit (0: none).
/// </remarks>
internal sealed record InfoDto(
    bool Enabled, string Provider, string Model, bool Cloud, int MaxToolRounds, string Host, string Profile = "medium", long DailyTokens = 0,
    bool Houses = false);

/// <summary>The API daph calls.</summary>
internal static partial class ChatEndpoints
{
    public const int MaxMessages = 40;
    public const int MaxMessageChars = 8000;

    public static void Map(WebApplication app)
    {
        app.MapGet("/v1/info", (ModelSettings settings, IOptions<QueryOptions> query) =>
        {
            LlmOptions o = settings.Current;
            ModelProfile profile = o.ResolvedProfile;
            return settings.Enabled
                ? TypedResults.Ok(new InfoDto(true, o.IsAnthropic ? "anthropic" : "openai", o.ResolvedModel, o.IsCloud, o.MaxToolRounds, o.Host,
                    profile.Name, o.DailyTokensPerUser, query.Value.HasHouses && o.MaySeePeople))
                : TypedResults.Ok(new InfoDto(false, "", "", false, o.MaxToolRounds, ""));
        }).RequireAuthorization(Permissions.AssistantUse);

        // The shipped modules and starter questions, for Administration > AI prompts and the chat's empty state.
        app.MapGet("/v1/verticals", (ModelSettings settings, IOptions<QueryOptions> query) => TypedResults.Ok<IReadOnlyList<VerticalDto>>(
            [.. Verticals.All.Concat(query.Value.HasHouses && settings.Current.MaySeePeople ? [Verticals.Houses] : []).Select(v => new VerticalDto(v.Preset, v.Title, v.Module.Trim(), v.Starters))]))
            .RequireAuthorization(Permissions.AssistantUse);

        // Questions and tokens per user, model and UTC day (admins).
        app.MapGet("/v1/usage", async (int? days, UsageLedger usage, CancellationToken ct) => TypedResults.Ok(await usage.RecentAsync(days ?? 30, ct).ConfigureAwait(false)))
            .RequireAuthorization(Permissions.UsageRead);

        app.MapPost("/v1/chat", ChatAsync).RequireAuthorization(Permissions.AssistantUse).RequireRateLimiting(ChatRateLimit.Policy);
    }

    /// <summary>Checks the request; null when it is good.</summary>
    internal static Dictionary<string, string[]>? Validate(ChatRequest body, bool houses = false)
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
        if (!ChatModes.IsKnown(body.Mode))
        {
            errors["mode"] = ["chat, outline, section or rewrite"];
        }
        if (body.Mode == ChatModes.Section && string.IsNullOrWhiteSpace(body.Section?.Heading))
        {
            errors["section.heading"] = ["the heading of the section to write"];
        }
        if (body.Section is { } section)
        {
            if (section.Heading is { Length: > 120 }) errors["section.heading"] = ["at most 120 characters"];
            if (section.Ask is { Length: > 400 }) errors["section.ask"] = ["at most 400 characters"];
            if (section.Others is { Count: > 20 }) errors["section.others"] = ["at most 20 headings"];
        }
        if (body.Scope is { } scope)
        {
            if (Verticals.IsHouses(scope.Preset))
            {
                if (!houses) errors["scope.preset"] = ["there are no houses here"];
                else if (body.Mode is not (null or ChatModes.Chat)) errors["mode"] = ["chat, for questions about houses"];
            }
            else if (scope.Preset is not null && !Verticals.IsKnown(scope.Preset)) errors["scope.preset"] = [$"one of {string.Join(", ", Verticals.All.Select(v => v.Preset))}"];
            if (scope.Workflows is { Count: > 20 }) errors["scope.workflows"] = ["at most 20 workflow ids"];
            if (scope.Filters is { Length: > 400 }) errors["scope.filters"] = ["at most 400 characters"];
        }
        return errors.Count == 0 ? null : errors;
    }

    private static async Task ChatAsync(
        ChatRequest body, HttpContext http, IChatClient model, IQueryTools queryTools, TileChecker checker,
        ModelSettings settings, PromptStore prompts, UsageLedger usage, TimeProvider clock, IOptions<QueryOptions> query, ILoggerFactory logs)
    {
        if (Validate(body, query.Value.HasHouses && settings.Current.MaySeePeople) is { } errors)
        {
            await TypedResults.ValidationProblem(errors).ExecuteAsync(http).ConfigureAwait(false);
            return;
        }
        if (!settings.Enabled)
        {
            await TypedResults.Problem(Off, statusCode: StatusCodes.Status409Conflict).ExecuteAsync(http).ConfigureAwait(false);
            return;
        }
        LlmOptions o = settings.Current;
        (string userId, string userName) = UsageLedger.Who(http.User);
        Reservation reserved = await usage.ReserveAsync(userId, userName, o.ResolvedModel, o.TokensPerAnswer, o.DailyTokensPerUser, http.RequestAborted).ConfigureAwait(false);
        if (reserved.Id is not { } reservation)
        {
            (string why, int status) = UsageLedger.Why(reserved);
            await TypedResults.Problem(why, statusCode: status).ExecuteAsync(http).ConfigureAwait(false);
            return;
        }
        var meter = new TokenMeter(o.TokensPerAnswer);
        try
        {
            await AnswerAsync(body, http, model, queryTools, checker, settings, prompts, meter, reserved.UserToday, clock, logs).ConfigureAwait(false);
        }
        finally
        {
            await usage.SettleAsync(reservation, meter).ConfigureAwait(false);
        }
    }

    private static async Task AnswerAsync(
        ChatRequest body, HttpContext http, IChatClient model, IQueryTools queryTools, TileChecker checker,
        ModelSettings settings, PromptStore prompts, TokenMeter meter, long usedToday, TimeProvider clock, ILoggerFactory logs)
    {
        string subject = http.Request.Headers[HeaderNames.Authorization].ToString()["Bearer ".Length..].Trim();
        LlmOptions o = settings.Current;
        ILogger log = logs.CreateLogger("Fbmcp.Assist.Chat");
        string mode = body.Mode ?? ChatModes.Chat;
        ModelProfile profile = o.ResolvedProfile;
        bool houses = Verticals.IsHouses(body.Scope?.Preset);
        Vertical? vertical = houses ? Verticals.Houses : Verticals.Find(body.Scope?.Preset);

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
            // A rewrite reads no data: it gets no tools at all.
            await using ToolSet data = mode == ChatModes.Rewrite ? new ToolSet([], null) : await queryTools.OpenAsync(turn, vertical?.Preset, ct).ConfigureAwait(false);
            List<AITool> tools = [.. data.Tools.Where(t => houses || profile.Tools is null || profile.Tools.Contains(t.Name, StringComparer.Ordinal))];
            switch (mode)
            {
                case ChatModes.Outline:
                    tools.Add(new ProposeOutlineFunction(turn));
                    break;
                case ChatModes.Section:
                    tools.Add(new ProposeTileFunction(checker, turn));
                    tools.Add(new WriteSectionFunction(turn));
                    break;
                // An answer about the houses is text: tiles draw workflows.
                case ChatModes.Chat when !houses:
                    tools.Add(new ProposeTileFunction(checker, turn));
                    break;
            }

            string notes = vertical is null || houses ? "" : await prompts.NotesAsync(vertical.Preset, subject, ct).ConfigureAwait(false);
            var context = new PromptContext(profile.CompactPrompt, mode, vertical, notes, body.Scope, body.Section);
            string prompt = Prompt.Build(clock.GetUtcNow(), body.Dashboard, o.MaxToolRounds, context);
            List<ChatMessage> messages = [new(ChatRole.System, prompt) { AdditionalProperties = new() { [PromptCacheClient.StableLength] = Prompt.StableLength(prompt) } }];
            messages.AddRange(Recent(body.Messages!, profile.HistoryAnswers).Select(m => new ChatMessage(m.Role == "user" ? ChatRole.User : ChatRole.Assistant, m.Content)));

            // Every model call of this answer, the retry's included, counts against one budget: MaxToolRounds.
            // And every one is counted in tokens.
            using var counted = new CountingChatClient(new MeteredModel(model, meter), meter, keepTools: o.IsAnthropic);
            using var loop = new FunctionInvokingChatClient(counted, logs)
            {
                MaximumIterationsPerRequest = o.MaxToolRounds,
                MaximumConsecutiveErrorsPerRequest = 2,
                IncludeDetailedErrors = true,
            };
            var options = new ChatOptions
            {
                Tools = tools.Count > 0 ? tools : null,
                MaxOutputTokens = o.MaxOutputTokens,
                ToolMode = tools.Count > 0 ? ChatToolMode.Auto : ChatToolMode.None,
                // A small model calls one tool at a time: it gets each result before it picks the next.
                AllowMultipleToolCalls = profile.ParallelTools ? null : false,
            };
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
            bool missing = mode switch
            {
                ChatModes.Outline or ChatModes.Section => !turn.Drafted,
                ChatModes.Rewrite => false,
                _ => (turn.Tiles == 0 && !HasAnswer(answer.ToString())) || IsPlanOnly(lastRound.ToString()),
            };
            if (left > 0 && missing && !meter.Spent)
            {
                // Models sometimes end with nothing, with only copies of daph's notes (which daph hides), or with only
                // what they were about to do ("I'll compare totals with the previous week ..."): the user would see no
                // answer. Ask once more, with what the model already read. The retry gets only the model calls the
                // first run left over, so a question never costs more than MaxToolRounds calls.
                messages.AddMessages(first);
                messages.Add(new ChatMessage(ChatRole.User, mode switch
                {
                    ChatModes.Outline => NudgeOutline,
                    ChatModes.Section => NudgeSection,
                    _ => houses ? NudgeHouses : Nudge,
                }));
                loop.MaximumIterationsPerRequest = left;
                toolSinceText = true;
                await RunAsync().ConfigureAwait(false);
            }
            if (mode is ChatModes.Outline or ChatModes.Section && !turn.Drafted)
            {
                await turn.ErrorAsync(mode == ChatModes.Outline ? NoOutline : NoSection, ct).ConfigureAwait(false);
            }
            else if (turn.Tiles == 0 && !HasAnswer(answer.ToString()))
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
            await turn.DoneAsync(meter.Input, meter.Output, LimitNotice(usedToday + meter.Input + meter.Output, o.DailyTokensPerUser), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // daph closed the stream (the user stopped the answer). Nothing more to send.
        }
        catch (Exception) when (off.IsCancellationRequested)
        {
            await turn.ErrorAsync(Off, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is Fbmcp.Auth.AuthServiceException or ModelContextProtocol.McpException || ModelErrors.IsKnown(e))
        {
            AnswerFailed(log, e);
            await turn.ErrorAsync(Explain(e, houses), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The last <paramref name="answers"/> answers with their questions, and the new question: what a model profile may
    /// see of the conversation. The kept part always starts with a question.
    /// </summary>
    internal static IReadOnlyList<ChatTurn> Recent(IReadOnlyList<ChatTurn> messages, int answers)
    {
        int keep = Math.Max(0, answers) * 2 + 1;
        if (messages.Count <= keep) return messages;
        int start = messages.Count - keep;
        while (start < messages.Count - 1 && messages[start].Role != "user") start++;
        return [.. messages.Skip(start)];
    }

    /// <summary>Counts the calls to the model of one answer, so a retry stays within the answer's budget.</summary>
    private sealed class CountingChatClient(IChatClient inner, TokenMeter meter, bool keepTools) : DelegatingChatClient(inner)
    {
        private int runCalls;
        private int runRounds;

        public int Calls { get; private set; }

        /// <summary>
        /// Starts a run of the loop that may make <paramref name="rounds"/> rounds of tool calls. Its call after the last
        /// round, or after the tokens set aside for the answer are used, is the one that must write the answer, so it gets no tools: a model that keeps calling tools there would
        /// end the answer with nothing. Claude still gets their list and is told not to call any: without the list it
        /// would have to read everything again at the full price.
        /// </summary>
        public void StartRun(int rounds)
        {
            runCalls = 0;
            runRounds = rounds;
        }

        private ChatOptions? Next(ChatOptions? options)
        {
            Calls++;
            if ((++runCalls <= runRounds && !meter.Spent) || options is null)
            {
                return options;
            }
            ChatOptions last = options.Clone();
            if (!keepTools) last.Tools = null;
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

    /// <summary>What daph shows when the user used their tokens for the day.</summary>
    internal const string LimitReached = "You've reached today's limit. You can ask again tomorrow.";

    /// <summary>What daph shows from 80% of the day's limit on. The answer that crosses the limit is always finished.</summary>
    internal static string? LimitNotice(long used, long limit) =>
        limit <= 0 || used < limit * 0.8 ? null
        : used >= limit ? LimitReached
        : "You're close to today's limit. Tomorrow you start fresh.";

    internal const string NoOutline = "The model did not propose an outline. Try again, or write the sections yourself.";

    internal const string NoSection = "The model did not write this section. Try again, or write it yourself.";

    /// <summary>Sent once when the model ended without calling propose_outline.</summary>
    internal const string NudgeOutline =
        "(From the portal, not the user.) You did not propose an outline. Call propose_outline now with a title and 3-7 sections.";

    /// <summary>Sent once when the model ended without calling write_section.</summary>
    internal const string NudgeSection =
        "(From the portal, not the user.) You did not write the section. Call write_section now with the text, using the data you already read.";

    /// <summary>What daph shows when AI mode is off.</summary>
    internal const string Off = "AI mode is off. An admin can switch it on in Administration > AI model.";

    /// <summary>What daph shows when the model used all its output tokens before it wrote an answer.</summary>
    internal static string OutOfTokens(int limit) =>
        $"The model ran out of output tokens ({limit}) before it wrote an answer, most likely while thinking. " +
        "Ask a narrower question, or an admin can raise Llm:MaxOutputTokens (LLM_MAX_OUTPUT_TOKENS) or choose another model.";

    /// <summary>Sent to the model, once, when its answer showed the user nothing.</summary>
    internal const string Nudge =
        "(From the portal, not the user.) Your last reply showed the user no answer: no tile and no finding, or only " +
        "what you were about to do. Do it now and answer my last question, with the data you already read. If it asks for charts, a dashboard or an overview, call propose_tile once per " +
        "tile, in this turn, then write the answer. Do not write [Data read: ...] or [Tiles shown: ...] notes.";

    /// <summary>The same for a question about the user's houses, which has no tiles.</summary>
    internal const string NudgeHouses =
        "(From the portal, not the user.) Your last reply gave the user no answer, or only what you were about to do. Do it " +
        "now and answer my last question in words, with the data you already read.";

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
    internal static string Explain(Exception e, bool houses = false) => ModelErrors.Cause(e) switch
    {
        ModelContextProtocol.McpException when houses => "Your houses could not be read. Try again in a moment.",
        HttpRequestException when houses => "Your houses or the model could not be reached. Try again in a moment.",
        OperationCanceledException => "The answer took too long and was stopped. Ask a narrower question.",
        Fbmcp.Auth.AuthServiceException t => t.Message,
        ModelContextProtocol.McpException => "The data tools (fbmcp-query) did not answer.",
        HttpRequestException { StatusCode: { } s } => $"A service answered with {(int)s}.",
        HttpRequestException => "A service could not be reached (the model, fbmcp-query or fbmcp-c).",
        _ => "The model did not answer.",
    };
}
