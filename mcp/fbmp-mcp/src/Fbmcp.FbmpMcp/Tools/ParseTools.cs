// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Fbmp;
using ModelContextProtocol.Server;
using static Fbmcp.FbmpMcp.Tools.ToolSupport;

namespace Fbmcp.FbmpMcp.Tools;

internal sealed record SourceOut(string Kind, string Name, long BytesRead, bool Cut);

internal sealed record CountsOut(ulong Seen, ulong Kept, ulong Malformed, int KeptWithoutTime);

internal sealed record TryOut(
    string Parser, SourceOut Source, CountsOut Counts, int Shown, IReadOnlyList<RecordOut> Records,
    IReadOnlyList<RecordOut> MalformedSamples, IReadOnlyList<string> Warnings, string Note);

internal sealed record FileStatsOut(string File, string Status, ulong Bytes, ulong Seen, ulong Kept, ulong Malformed, ulong BytesSkipped);

internal sealed record ParseFilesOut(
    string Parser, int Files, bool FilesCut, ulong Kept, bool StoppedEarly, int Shown, IReadOnlyList<RecordOut> Records,
    IReadOnlyList<FileStatsOut> PerFile, IReadOnlyList<string> Warnings, string Note);

internal sealed record ValueCountOut(string Value, long Count);

internal sealed record DayCountOut(string Day, long Count);

internal sealed record CountMatchesOut(
    string Parser, int Files, bool FilesCut, ulong Seen, ulong Kept, ulong Malformed, string? FirstTime, string? LastTime,
    long KeptWithoutTime, string? GroupBy, int Groups, IReadOnlyList<ValueCountOut>? TopValues, IReadOnlyList<DayCountOut>? PerDay,
    IReadOnlyList<FileStatsOut> PerFile, IReadOnlyList<string> Warnings, string Note);

/// <summary>Runs fbmp on sample text or on files inside the allowed folders.</summary>
[McpServerToolType]
internal sealed class ParseTools(FbmpEngine engine, PathGuard guard)
{
    private const int MaxSampleBytes = 1024 * 1024;
    private const int MalformedSampleCount = 5;
    private const int PerFileShown = 50;

    [McpServerTool(Name = "try_parser", Title = "Try a parser on sample lines", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Parses sample log lines with a 'parse' object and shows the records fbmp makes: time, attributes, line number. " +
        "Give either 'text' (lines pasted in) or 'file' (the start of a file in an allowed folder). Also counts lines the " +
        "parser could not read and shows a few of them, so you can fix the pattern. Use it to write or fix a workflow's " +
        "parse section before running it on many files.")]
    public TryOut TryParser(
        [Description("The parse section: {\"parser\":..., \"settings\":{...}, \"options\":{...}, \"filter\":{...}}. See list_parsers.")]
        JsonElement parse,
        [Description("Log lines to parse. Use this or 'file'.")] string? text = null,
        [Description("A log file to read the start of, relative to the first allowed folder or absolute. Use this or 'text'.")] string? file = null,
        [Description("How many bytes of 'file' to read, 1 to 1048576. Cut at the last full line.")] int maxBytes = 65536,
        [Description("How many records to show, 1 to 200.")] int maxRecords = 20) => Run(() =>
    {
        Clamp(maxRecords, 1, 200, nameof(maxRecords));
        Clamp(maxBytes, 1, MaxSampleBytes, nameof(maxBytes));
        if (string.IsNullOrEmpty(text) == string.IsNullOrEmpty(file))
        {
            throw new ArgumentException("Give exactly one of 'text' or 'file'.");
        }
        ParseSpec spec = engine.ReadSpec(parse);

        byte[] bytes;
        SourceOut source;
        if (!string.IsNullOrEmpty(text))
        {
            bytes = Encoding.UTF8.GetBytes(text);
            source = new SourceOut("text", "text", bytes.Length, false);
        }
        else
        {
            string full = guard.File(file!);
            (bytes, bool cut) = ReadStart(full, maxBytes);
            source = new SourceOut("file", guard.Display(full), bytes.Length, cut);
        }

        using FbmpSession session = engine.Session(spec.Config);
        using FbmpResults results = session.ParseMemory(source.Name, bytes);
        FbmpInputStats stats = results.Inputs.Count > 0 ? results.Inputs[0] : new FbmpInputStats(results.Status, 0, 0, 0, 0, 0);
        CheckStatus(results.Status);

        var records = new List<RecordOut>();
        int withoutTime = 0;
        foreach (FbmpRecord r in results)
        {
            if (!r.HasTime) withoutTime++;
            if (records.Count < maxRecords) records.Add(FbmpEngine.ToOut(r, null));
        }

        IReadOnlyList<RecordOut> malformed = stats.Malformed > 0 && !spec.Config.Options.KeepMalformed
            ? MalformedSamples(spec, source.Name, bytes)
            : [];

        var warnings = new List<string>(spec.Warnings);
        if (results.Count > 0 && withoutTime == results.Count && spec.Config.Parser != "lines")
        {
            warnings.Add("No record has a time. Time filters and per-day counts need one: check the time field (%{ts:...}) or time_keys.");
        }
        if (stats.Seen > 0 && stats.Malformed * 2 > stats.Seen)
        {
            warnings.Add($"{stats.Malformed} of {stats.Seen} records could not be read: the parser or its settings probably do not fit this log.");
        }
        if (source.Cut)
        {
            warnings.Add("The sample was cut to maxBytes; a multi-line record at the end may be incomplete.");
        }

        return new TryOut(
            spec.Config.Parser, source, new CountsOut(stats.Seen, stats.Matched, stats.Malformed, withoutTime),
            records.Count, records, malformed, warnings,
            "seen: records the parser read (with a filter, fbmp skips lines that cannot match without reading them, so seen can be lower " +
            "than the line count); kept: those that passed the filter; malformed: lines it could not read. " +
            "Attributes are shortened to " + FbmpEngine.MaxValueChars + " characters.");
    });

    [McpServerTool(Name = "parse_files", Title = "Parse log files", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Parses whole files or folders in the allowed folders with a 'parse' object and returns the first kept records " +
        "and counts per file. Parsing stops once maxRecords records are kept, so the counts then cover only the part read " +
        "(stoppedEarly). For totals over everything, use count_matches.")]
    public ParseFilesOut ParseFiles(
        [Description("The parse section: {\"parser\":..., \"settings\":{...}, \"options\":{...}, \"filter\":{...}}. See list_parsers.")]
        JsonElement parse,
        [Description("Files, folders or globs (logs/*.log), relative to the first allowed folder or absolute.")] string[] paths,
        [Description("For folders: which files, as a glob such as **/*.log. Default: every file.")] string? glob = null,
        [Description("How many kept records to return, 1 to 500.")] int maxRecords = 50,
        [Description("At most this many files, 1 to 1000.")] int maxFiles = 200) => Run(() =>
    {
        Clamp(maxRecords, 1, 500, nameof(maxRecords));
        Clamp(maxFiles, 1, 1000, nameof(maxFiles));
        ParseSpec spec = engine.ReadSpec(parse);
        (IReadOnlyList<string> files, bool filesCut) = guard.Expand(paths ?? [], glob, maxFiles);

        using FbmpSession session = engine.Session(spec.Config, (ulong)maxRecords);
        using FbmpResults results = session.ParseFiles(files);
        CheckStatus(results.Status);
        IReadOnlyList<FbmpInputStats> inputs = results.Inputs;

        var records = new List<RecordOut>();
        foreach (FbmpRecord r in results)
        {
            if (records.Count >= maxRecords) break;
            records.Add(FbmpEngine.ToOut(r, Name(files, r.InputIndex)));
        }
        ulong kept = (ulong)results.Count;
        bool stoppedEarly = kept >= (ulong)maxRecords;

        var warnings = new List<string>(spec.Warnings);
        if (filesCut) warnings.Add($"More than {maxFiles} files matched; only the first {maxFiles} (by path) were read.");

        return new ParseFilesOut(
            spec.Config.Parser, files.Count, filesCut, kept, stoppedEarly, records.Count, records,
            PerFile(files, inputs), warnings,
            stoppedEarly
                ? $"Stopped after {maxRecords} kept records: kept and the per-file counts cover only what was read until then."
                : "Every file was read to the end.");
    });

    [McpServerTool(Name = "count_matches", Title = "Count matching records", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Parses whole files or folders in the allowed folders with a 'parse' object and counts the kept records: in total, " +
        "per file, per UTC day (perDay), and per value of one attribute (groupBy, for example level or logger). Returns " +
        "counts, not records. Use it for questions such as \"how many timeouts per day\" or \"which loggers report errors\".")]
    public CountMatchesOut CountMatches(
        [Description("The parse section: {\"parser\":..., \"settings\":{...}, \"options\":{...}, \"filter\":{...}}. See list_parsers.")]
        JsonElement parse,
        [Description("Files, folders or globs (logs/*.log), relative to the first allowed folder or absolute.")] string[] paths,
        [Description("For folders: which files, as a glob such as **/*.log. Default: every file.")] string? glob = null,
        [Description("An attribute to count the values of, for example level. Records without it count as \"\".")] string? groupBy = null,
        [Description("How many groupBy values to return, the most frequent first, 1 to 200.")] int top = 20,
        [Description("Also count kept records per UTC day.")] bool perDay = false,
        [Description("At most this many files, 1 to 5000.")] int maxFiles = 1000) => Run(() =>
    {
        Clamp(top, 1, 200, nameof(top));
        Clamp(maxFiles, 1, 5000, nameof(maxFiles));
        ParseSpec spec = engine.ReadSpec(parse);
        (IReadOnlyList<string> files, bool filesCut) = guard.Expand(paths ?? [], glob, maxFiles);
        string? group = string.IsNullOrWhiteSpace(groupBy) ? null : groupBy.Trim();

        using FbmpSession session = engine.Session(spec.Config);
        using FbmpResults results = session.ParseFiles(files);
        CheckStatus(results.Status);
        IReadOnlyList<FbmpInputStats> inputs = results.Inputs;

        long? first = null, last = null;
        long withoutTime = 0;
        var values = group is null ? null : new Dictionary<string, long>(StringComparer.Ordinal);
        var days = perDay ? new SortedDictionary<string, long>(StringComparer.Ordinal) : null;
        foreach (FbmpRecord r in results)
        {
            if (r.HasTime)
            {
                long ts = r.TimestampNs;
                if (first is null || ts < first) first = ts;
                if (last is null || ts > last) last = ts;
                if (days is not null)
                {
                    string day = FbmpEngine.Iso(ts)[..10];
                    days[day] = days.GetValueOrDefault(day) + 1;
                }
            }
            else
            {
                withoutTime++;
            }
            if (values is not null)
            {
                string v = FbmpEngine.Truncate(r.GetString(group!), FbmpEngine.MaxValueChars);
                values[v] = values.GetValueOrDefault(v) + 1;
            }
        }

        var warnings = new List<string>(spec.Warnings);
        if (filesCut) warnings.Add($"More than {maxFiles} files matched; only the first {maxFiles} (by path) were counted.");
        if (perDay && withoutTime > 0) warnings.Add($"{withoutTime} kept records have no time and are not in perDay.");

        ulong seen = 0, malformed = 0;
        foreach (FbmpInputStats s in inputs)
        {
            seen += s.Seen;
            malformed += s.Malformed;
        }

        return new CountMatchesOut(
            spec.Config.Parser, files.Count, filesCut, seen, (ulong)results.Count, malformed,
            first is null ? null : FbmpEngine.Iso(first.Value), last is null ? null : FbmpEngine.Iso(last.Value), withoutTime,
            group, values?.Count ?? 0,
            values?.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(top)
                .Select(kv => new ValueCountOut(kv.Key, kv.Value)).ToList(),
            days?.Select(kv => new DayCountOut(kv.Key, kv.Value)).ToList(),
            PerFile(files, inputs), warnings,
            "seen: records the parser read (with a filter, lines that cannot match are skipped unread); kept: those that passed the " +
            "filter; malformed: lines it could not read. Days are UTC." +
            (files.Count > PerFileShown ? $" perFile lists the {PerFileShown} files with the most kept records." : ""));
    });

    private List<RecordOut> MalformedSamples(ParseSpec spec, string name, byte[] bytes)
    {
        using FbmpSession session = engine.Session(spec.Config, keepMalformed: true, noFilter: true);
        using FbmpResults results = session.ParseMemory(name, bytes);
        var samples = new List<RecordOut>();
        foreach (FbmpRecord r in results)
        {
            if ((r.Flags & 1) != 0)
            {
                samples.Add(FbmpEngine.ToOut(r, null));
                if (samples.Count == MalformedSampleCount) break;
            }
        }
        return samples;
    }

    private List<FileStatsOut> PerFile(IReadOnlyList<string> files, IReadOnlyList<FbmpInputStats> inputs)
    {
        var list = new List<FileStatsOut>(inputs.Count);
        for (int i = 0; i < inputs.Count && i < files.Count; i++)
        {
            FbmpInputStats s = inputs[i];
            list.Add(new FileStatsOut(guard.Display(files[i]), s.Status.ToString(), s.Bytes, s.Seen, s.Matched, s.Malformed, s.BytesSkipped));
        }
        return list.Count <= PerFileShown
            ? list
            : list.OrderByDescending(f => f.Kept).ThenBy(f => f.File, StringComparer.Ordinal).Take(PerFileShown).ToList();
    }

    private string Name(IReadOnlyList<string> files, uint input) =>
        input < files.Count ? guard.Display(files[(int)input]) : $"input {input}";

    /// <summary>Results come back on errors too. A license error stops everything; per-file errors show in perFile.</summary>
    internal static void CheckStatus(FbmpStatus status)
    {
        if (status is FbmpStatus.LicenseMissing or FbmpStatus.LicenseInvalid or FbmpStatus.LicenseExpired)
        {
            throw new InvalidOperationException(FbmpEngine.LicenseMessage(status));
        }
    }

    /// <summary>The first bytes of a file, cut after the last newline when the file is longer.</summary>
    internal static (byte[] Bytes, bool Cut) ReadStart(string path, int maxBytes)
    {
        using FileStream fs = File.OpenRead(path);
        var buffer = new byte[(int)Math.Min(maxBytes, fs.Length)];
        int read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        bool cut = fs.Length > read;
        int end = read;
        if (cut)
        {
            int nl = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
            if (nl >= 0) end = nl + 1;
        }
        return (buffer.AsSpan(0, end).ToArray(), cut);
    }
}
