// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;

namespace Fbmcp.Query;

/// <summary>A resolved time range: <c>[From, To)</c> in UTC, and how it was asked for.</summary>
internal sealed partial record TimeRange(DateTimeOffset From, DateTimeOffset To, string Label)
{
    /// <summary>The range used when a tool gets neither <c>range</c> nor <c>from</c>/<c>to</c>.</summary>
    public const string DefaultRange = "last_7d";

    /// <summary>Text for tool parameter descriptions, so every tool explains ranges the same way.</summary>
    public const string RangeHelp =
        "Relative range, resolved in UTC. last_Nd = the N most recent UTC calendar days including today " +
        "(last_7d starts at 00:00 UTC six days ago and ends now). last_Nh = the last N hours, rolling. " +
        "Also today, yesterday, and last_week (= last_7d). Default last_7d. Ignored when from or to is given.";

    public const string FromHelp =
        "Start of the range, ISO 8601 (2026-11-30 or 2026-11-30T08:00:00Z). A date alone means 00:00 UTC that day.";

    public const string ToHelp =
        "End of the range, exclusive, ISO 8601. A date alone includes that whole day. Default: now.";

    private const int MaxDays = 366;

    /// <summary>Resolves the tool arguments into a range. Throws <see cref="ArgumentException"/> with a message for the model.</summary>
    public static TimeRange Resolve(string? range, string? from, string? to, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        DateTimeOffset now = clock.GetUtcNow();

        if (!string.IsNullOrWhiteSpace(from) || !string.IsNullOrWhiteSpace(to))
        {
            DateTimeOffset end = string.IsNullOrWhiteSpace(to) ? now : ParseInstant(to, isEnd: true, "to");
            DateTimeOffset start = string.IsNullOrWhiteSpace(from)
                ? end.AddDays(-7)
                : ParseInstant(from, isEnd: false, "from");
            if (start >= end)
            {
                throw new ArgumentException($"'from' ({Iso(start)}) must be before 'to' ({Iso(end)}).");
            }
            if (end - start > TimeSpan.FromDays(MaxDays))
            {
                throw new ArgumentException($"The range may be at most {MaxDays} days.");
            }
            return new TimeRange(start, end, $"{Iso(start)} to {Iso(end)}");
        }

        string r = string.IsNullOrWhiteSpace(range) ? DefaultRange : range.Trim().ToLowerInvariant();
        DateTimeOffset today = new(now.UtcDateTime.Date, TimeSpan.Zero);
        switch (r)
        {
            case "today":
                return new TimeRange(today, now, $"today (UTC, {Day(today)} 00:00 to now)");
            case "yesterday":
                return new TimeRange(today.AddDays(-1), today, $"yesterday (UTC, {Day(today.AddDays(-1))})");
            case "last_week":
                r = "last_7d";
                break;
        }

        Match m = RelativePattern().Match(r);
        if (!m.Success)
        {
            throw new ArgumentException(
                $"Unknown range '{range}'. Use last_Nd (e.g. last_7d), last_Nh (e.g. last_24h), today, yesterday or last_week, or give from/to.");
        }
        int n = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        if (m.Groups["unit"].Value == "d")
        {
            if (n is < 1 or > MaxDays)
            {
                throw new ArgumentException($"last_Nd takes N from 1 to {MaxDays}.");
            }
            DateTimeOffset start = today.AddDays(-(n - 1));
            string what = n == 1 ? "1 day" : $"{n} days";
            return new TimeRange(start, now, $"last {what} (UTC calendar days, {Day(start)} 00:00 to now)");
        }
        if (n is < 1 or > MaxDays * 24)
        {
            throw new ArgumentException($"last_Nh takes N from 1 to {MaxDays * 24}.");
        }
        DateTimeOffset hoursStart = now.AddHours(-n);
        return new TimeRange(hoursStart, now, $"last {n} hours ({Iso(hoursStart)} to now)");
    }

    public static string Iso(DateTimeOffset t) =>
        t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseInstant(string text, bool isEnd, string name)
    {
        string s = text.Trim();
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d))
        {
            DateTimeOffset midnight = new(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            return isEnd ? midnight.AddDays(1) : midnight;
        }
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset t))
        {
            return t;
        }
        throw new ArgumentException($"'{name}' is not an ISO 8601 date or time: '{text}'.");
    }

    [GeneratedRegex("^last_(?<n>[0-9]{1,4})(?<unit>[dh])$", RegexOptions.CultureInvariant)]
    private static partial Regex RelativePattern();
}
