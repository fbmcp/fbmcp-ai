// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Fbmcp.Assist.Llm;

namespace Fbmcp.Assist.Chat;

/// <summary>One user's use of one model on one UTC day.</summary>
/// <param name="Work"><c>assistant</c>, or <c>guests</c>: what is done by itself with the texts of an owner's guests.</param>
internal sealed record UsageRow(string Day, string UserId, string UserName, string Work, string Model, int Questions, long InputTokens, long OutputTokens);

/// <summary>Whether an answer may begin.</summary>
/// <param name="Id">What to settle at its end; null: it may not begin.</param>
/// <param name="Reached"><c>day</c> or <c>month</c>: the limit that is used up. Null without an id: nobody could count.</param>
/// <param name="UserToday">What the user used today before this answer.</param>
internal sealed record Reservation(Guid? Id, string? Reached = null, long UserToday = 0);

/// <summary>
/// The questions and tokens of each user, and the limits on them: a user's day
/// (<see cref="LlmOptions.DailyTokensPerUser"/>) and the installation's month, which admins set. fbmcp-c keeps both, so
/// they hold across every copy of this service. The calls are this service's own and carry no token of the user: a user
/// must not be able to change their own count. No model is asked before fbmcp-c has set the tokens aside. When it does
/// not answer, the assistant pauses.
/// </summary>
internal sealed partial class UsageLedger(IHttpClientFactory http, ILogger<UsageLedger> log)
{
    public const string HttpClientName = "fbmcp-c-usage";
    private const string Path = "/internal/v1/assistant-usage";
    private const int Tries = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What people see when the use cannot be counted.</summary>
    internal const string Paused = "The assistant is paused, because its use cannot be counted right now. Try again in a few minutes.";

    /// <summary>What people see when the month's budget is used up.</summary>
    internal const string MonthReached = "This month's AI budget is used up. An admin can raise it, and it starts again next month.";

    /// <summary>Sets tokens aside for one answer.</summary>
    /// <param name="dailyTokens">The user's limit for the day; 0: only the installation's month counts.</param>
    public async Task<Reservation> ReserveAsync(string userId, string userName, string model, long tokens, long dailyTokens, CancellationToken ct)
    {
        try
        {
            using HttpClient c = Client();
            using HttpResponseMessage r = await c.PostAsJsonAsync($"{Path}/reservations", new { userId, userName, model, tokens, dailyTokens }, Json, ct).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            return await r.Content.ReadFromJsonAsync<Reservation>(Json, ct).ConfigureAwait(false) ?? new Reservation(null);
        }
        catch (Exception e) when (IsUnavailable(e, ct))
        {
            NotReserved(log, e);
            return new Reservation(null);
        }
    }

    /// <summary>
    /// Replaces what was set aside by what the answer used. Not cancelled with the question: a stopped answer used its
    /// tokens too. When it does not arrive, what was set aside stays counted.
    /// </summary>
    public async Task SettleAsync(Guid id, TokenMeter used)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using HttpClient c = Client();
                using HttpResponseMessage r = await c.PostAsJsonAsync(
                    $"{Path}/reservations/{id}/settle", new { inputTokens = used.Input, outputTokens = used.Output }, Json, CancellationToken.None).ConfigureAwait(false);
                // Not found: an earlier try arrived, and only its answer was lost.
                if (r.StatusCode != System.Net.HttpStatusCode.NotFound) r.EnsureSuccessStatusCode();
                return;
            }
            catch (Exception e) when (IsUnavailable(e, CancellationToken.None))
            {
                if (attempt == Tries)
                {
                    NotSettled(log, e);
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The id and the name that a user's tokens are counted under.</summary>
    public static (string Id, string Name) Who(System.Security.Claims.ClaimsPrincipal user)
    {
        string id = user.FindFirst("sub")?.Value ?? "";
        return (id, user.FindFirst("preferred_username")?.Value is { Length: > 0 } name ? name : id);
    }

    /// <summary>Why an answer may not begin, for the person who asked; with the status that fits.</summary>
    public static (string Text, int Status) Why(Reservation r) => r.Reached switch
    {
        "day" => (ChatEndpoints.LimitReached, StatusCodes.Status429TooManyRequests),
        "month" => (MonthReached, StatusCodes.Status429TooManyRequests),
        _ => (Paused, StatusCodes.Status503ServiceUnavailable),
    };

    /// <summary>The last <paramref name="days"/> days, newest first, then by user and model.</summary>
    public async Task<IReadOnlyList<UsageRow>> RecentAsync(int days, CancellationToken ct)
    {
        using HttpClient c = Client();
        return await c.GetFromJsonAsync<List<UsageRow>>(string.Create(CultureInfo.InvariantCulture, $"{Path}?days={days}"), Json, ct).ConfigureAwait(false) ?? [];
    }

    private HttpClient Client() => http.CreateClient(HttpClientName);

    private static bool IsUnavailable(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The assistant is paused: fbmcp-c did not set tokens aside")]
    private static partial void NotReserved(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "fbmcp-c did not take an answer's use: what was set aside for it stays counted")]
    private static partial void NotSettled(ILogger logger, Exception error);
}
