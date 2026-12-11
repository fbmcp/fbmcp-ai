// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Fbmcp.Assist;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Chat;

/// <summary>One user's use of one model on one UTC day.</summary>
internal sealed record UsageRow(string Day, string UserId, string UserName, string Model, int Questions, long InputTokens, long OutputTokens);

/// <summary>
/// How many questions and tokens each user asked of each model per UTC day (docs/features/ai-usage.md). Admins see it
/// in daph's Usage page; <see cref="LlmOptions.DailyTokensPerUser"/> caps a user's day. Kept in
/// <see cref="LlmOptions.UsageFile"/> for 90 days. It holds names and counts only, never questions or answers.
/// </summary>
internal sealed partial class UsageLedger
{
    public const int KeepDays = 90;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string file;
    private readonly TimeProvider clock;
    private readonly ILogger<UsageLedger> log;
    private readonly Lock gate = new();
    private readonly Dictionary<(string Day, string User, string Model), UsageRow> rows = [];

    public UsageLedger(IOptions<LlmOptions> options, IHostEnvironment env, TimeProvider clock, ILogger<UsageLedger> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(env);
        file = Path.GetFullPath(options.Value.UsageFile, env.ContentRootPath);
        this.clock = clock;
        this.log = log;
        Load();
    }

    private string Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The tokens <paramref name="userId"/> used today, all models together.</summary>
    public long TodayTokens(string userId)
    {
        string today = Today;
        lock (gate)
        {
            return rows.Values.Where(r => r.Day == today && r.UserId == userId).Sum(r => r.InputTokens + r.OutputTokens);
        }
    }

    /// <summary>Counts one answer and saves the file.</summary>
    public void Record(string userId, string userName, string model, long inputTokens, long outputTokens)
    {
        string today = Today;
        lock (gate)
        {
            var key = (today, userId, model);
            UsageRow row = rows.TryGetValue(key, out UsageRow? r) ? r : new UsageRow(today, userId, userName, model, 0, 0, 0);
            rows[key] = row with
            {
                UserName = userName,
                Questions = row.Questions + 1,
                InputTokens = row.InputTokens + Math.Max(0, inputTokens),
                OutputTokens = row.OutputTokens + Math.Max(0, outputTokens),
            };
            string oldest = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-KeepDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var old in rows.Keys.Where(k => string.CompareOrdinal(k.Day, oldest) < 0).ToList()) rows.Remove(old);
            Save();
        }
    }

    /// <summary>The last <paramref name="days"/> days, newest first, then by user and model.</summary>
    public IReadOnlyList<UsageRow> Recent(int days)
    {
        string from = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-Math.Clamp(days, 1, KeepDays) + 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (gate)
        {
            return [.. rows.Values.Where(r => string.CompareOrdinal(r.Day, from) >= 0)
                .OrderByDescending(r => r.Day, StringComparer.Ordinal).ThenBy(r => r.UserName, StringComparer.Ordinal).ThenBy(r => r.Model, StringComparer.Ordinal)];
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(rows.Values.ToList(), Json));
            File.Move(temp, file, overwrite: true);
        }
        catch (IOException e)
        {
            UsageUnwritable(log, file, e);
        }
        catch (UnauthorizedAccessException e)
        {
            UsageUnwritable(log, file, e);
        }
    }

    private void Load()
    {
        if (!File.Exists(file)) return;
        try
        {
            foreach (UsageRow r in JsonSerializer.Deserialize<List<UsageRow>>(File.ReadAllText(file), Json) ?? [])
            {
                rows[(r.Day, r.UserId, r.Model)] = r;
            }
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            UsageUnwritable(log, file, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The AI usage file {File} could not be read or written")]
    private static partial void UsageUnwritable(ILogger logger, string file, Exception error);
}
