// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Fbme;
using ModelContextProtocol.Server;
using static Fbmcp.FbmeMcp.Tools.ToolSupport;

namespace Fbmcp.FbmeMcp.Tools;

internal sealed record ArchiveOut(string Archive, string Status, int Files, string? Hint = null);

internal sealed record FileOut(
    string Archive, string Path, ulong Size, ulong CompressedSize, string Method, string? Modified,
    string? InnerArchive = null, bool? ReadInPlace = null, string? Status = null, string? Hint = null, string? WrittenTo = null);

internal sealed record ExtensionCountOut(string Extension, int Files, ulong Bytes);

internal sealed record ListOut(
    int Archives, bool ArchivesCut, int Files, ulong TotalBytes, int Shown, IReadOnlyList<FileOut> FileList,
    IReadOnlyList<ExtensionCountOut> ByExtension, IReadOnlyList<ArchiveOut> PerArchive, IReadOnlyList<string> Warnings, string Note);

internal sealed record ReadOut(
    string Archive, string Path, string? InnerArchive, ulong Size, int BytesReturned, bool Cut, string Encoding, bool Binary,
    string? Text, string? HexPreview, string Note);

internal sealed record ExtractOut(
    string OutputFolder, int Archives, int Written, ulong BytesWritten, int Failed, int Shown, IReadOnlyList<FileOut> Files,
    IReadOnlyList<ArchiveOut> PerArchive, IReadOnlyList<string> Warnings);

internal sealed record LicenseOut(string State, bool Usable, bool InGrace, bool ExpiringSoon, string? Customer, string? ExpiresAt);

internal sealed record ServerInfoOut(
    string ServerVersion, string FbmeVersion, LicenseOut License, IReadOnlyList<string> Roots, string? Output, bool WritingAllowed);

/// <summary>Lists, reads and extracts files in archives inside the allowed folders.</summary>
[McpServerToolType]
internal sealed class ArchiveTools(FbmeEngine engine, PathGuard guard)
{
    private const int MaxReadBytes = 1024 * 1024;
    private const int PerArchiveShown = 100;

    private const string ExtractDescription =
        "Optional. The same object as a workflow config's \"extract\" section: kind (zip, cab, zipWithCab, cabWithZip, " +
        "cabWithCab), folder (inside the archive, \"\" is the root), match {extensions, globs, pathGlobs, recursive, " +
        "caseSensitive}, nested {innerDetect, innerFolder}. Left out: every file, in every folder, kind from the file extension.";

    [McpServerTool(Name = "list_files", Title = "List files in archives", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the files in ZIP or CAB archives (also archives inside archives) without decoding anything: path, size, " +
        "compression, time. With 'extract' it lists only what that workflow extract section would match, so use it to " +
        "write or check a workflow's extract section. Without it, it lists every file. Archives must be in the allowed folders.")]
    public ListOut ListFiles(
        [Description("Archive files, folders of archives, or globs (logs/*.zip), relative to the first allowed folder or absolute.")] string[] archives,
        [Description(ExtractDescription)] JsonElement? extract = null,
        [Description("For folders: which archives, as a glob such as **/*.zip. Default: by kind (*.zip or *.cab, in every subfolder).")] string? glob = null,
        [Description("How many files to list, 1 to 1000. Totals cover all of them.")] int maxFiles = 200,
        [Description("At most this many archives, 1 to 5000.")] int maxArchives = 500) => Run(() =>
    {
        Clamp(maxFiles, 1, 1000, nameof(maxFiles));
        Clamp(maxArchives, 1, 5000, nameof(maxArchives));
        (ExtractSpec spec, IReadOnlyList<string> files, bool cut) = Inputs(archives, extract, glob, maxArchives);

        using FbmeManifest manifest = engine.Run(spec.Config, files, FbmeOutputMode.Locations);
        List<FbmeFileRecord> matched = manifest.Files.ToList();

        var warnings = new List<string>(spec.Warnings);
        if (cut) warnings.Add($"More than {maxArchives} archives matched; only the first {maxArchives} (by path) were read.");
        warnings.AddRange(KindWarnings(manifest));
        if (matched.Count == 0 && !spec.Default)
        {
            warnings.Add("No file matched. Without 'extract', list_files shows every file, which helps to pick folder and match.");
        }

        var byExt = matched
            .GroupBy(f => string.IsNullOrEmpty(f.Extension) ? "(none)" : f.Extension.ToLowerInvariant(), StringComparer.Ordinal)
            .Select(g => new ExtensionCountOut(g.Key, g.Count(), (ulong)g.Sum(f => (decimal)f.UncompressedSize)))
            .OrderByDescending(x => x.Files).ThenBy(x => x.Extension, StringComparer.Ordinal).Take(20).ToList();

        List<FileOut> shown = matched.Take(maxFiles).Select(ToOut).ToList();
        return new ListOut(
            files.Count, cut, matched.Count, (ulong)matched.Sum(f => (decimal)f.UncompressedSize), shown.Count, shown, byExt,
            PerArchive(manifest, files), warnings,
            "size is uncompressed. readInPlace: fbmp can parse the file straight from the archive, without decoding " +
            "(stored files). compressedSize is 0 for CAB files: a CAB compresses whole folders, not single files. modified has " +
            "no Z when the archive gives local time (ZIP DOS times).");
    });

    [McpServerTool(Name = "read_file", Title = "Read a file in an archive", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns the start of one file inside a ZIP or CAB archive as text (UTF-8, or UTF-16 with a byte order mark), " +
        "or a hex preview if it is binary. Use it to look at a log inside an archive, for example before writing an " +
        "fbmp parse section. Get the path from list_files.")]
    public ReadOut ReadFile(
        [Description("The archive, relative to the first allowed folder or absolute.")] string archive,
        [Description("The file's path inside the archive, as list_files shows it.")] string path,
        [Description("For files in an inner archive: the inner archive's path, as list_files shows it.")] string? innerArchive = null,
        [Description(ExtractDescription + " Needed for nested kinds; for plain archives only kind matters.")] JsonElement? extract = null,
        [Description("How many bytes to return, 1 to 1048576.")] int maxBytes = 65536) => Run(() =>
    {
        Clamp(maxBytes, 1, MaxReadBytes, nameof(maxBytes));
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("'path' is required: the file's path inside the archive, from list_files.");
        }
        string full = guard.File(archive);
        ExtractSpec spec = FbmeEngine.ReadSpec(extract, [full]);
        string want = Normalize(path);
        string? wantInner = string.IsNullOrWhiteSpace(innerArchive) ? null : Normalize(innerArchive);

        // Match by name only, in the file's folder, then compare whole paths in the callback.
        int slash = want.LastIndexOf('/');
        ExtractConfig config = spec.Config with
        {
            Folder = slash < 0 ? "" : want[..slash],
            Match = new MatchConfig { Globs = [EscapeGlob(want[(slash + 1)..])], Recursive = false, CaseSensitive = false },
        };

        var buffer = new MemoryStream();
        FbmeFileRecord? found = null;
        bool cut = false;
        using FbmeManifest manifest = engine.Run(config, [full], FbmeOutputMode.Callback, onChunk: (in FbmeChunk chunk) =>
        {
            if (Normalize(chunk.Path) != want || (wantInner is not null && Normalize(chunk.InnerArchive) != wantInner))
            {
                return FbmeCallbackAction.SkipRestOfFile;
            }
            found ??= chunk.GetRecord();
            int room = maxBytes - (int)buffer.Length;
            ReadOnlySpan<byte> data = chunk.Data;
            buffer.Write(data[..Math.Min(room, data.Length)]);
            if (data.Length > room)
            {
                cut = true;
                return FbmeCallbackAction.StopAll;
            }
            return chunk.Last ? FbmeCallbackAction.StopAll : FbmeCallbackAction.Continue;
        }, adjust: r => r with { ChunkSize = (ulong)Math.Min(maxBytes + 1, 1 << 20) });

        if (found is null)
        {
            FbmeFileRecord? failed = manifest.Files.FirstOrDefault(f => Normalize(f.Path) == want && !f.Ok);
            if (failed is not null)
            {
                throw new ArgumentException($"fbme could not read '{path}' ({failed.Status}). {FbmeEngine.Hint(failed.Status)}");
            }
            string? kind = KindWarnings(manifest).FirstOrDefault();
            throw new ArgumentException(
                $"'{path}' was not found in '{guard.Display(full)}'." + (kind is null ? " Check the path with list_files." : " " + kind));
        }

        byte[] bytes = buffer.ToArray();
        (string encoding, string? text, bool binary) = Decode(bytes, cut);
        return new ReadOut(
            guard.Display(full), found.Path, string.IsNullOrEmpty(found.InnerArchive) ? null : found.InnerArchive,
            found.UncompressedSize, bytes.Length, cut, encoding, binary, text,
            binary ? Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 256))) : null,
            cut
                ? $"Only the first {bytes.Length} of {found.UncompressedSize} bytes; the file's CRC was not checked."
                : "The whole file; its CRC was checked.");
    });

    [McpServerTool(Name = "extract_files", Title = "Extract files from archives", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Writes the files that 'extract' matches into a folder inside the server's output folder. Works only when the " +
        "server was started with --output. Checks the total size first and refuses more than maxTotalBytes. By default " +
        "it never replaces existing files (overwrite: error). Ask the user before extracting large amounts.")]
    public ExtractOut ExtractFiles(
        [Description("Archive files, folders of archives, or globs (logs/*.zip), relative to the first allowed folder or absolute.")] string[] archives,
        [Description("A folder name inside the output folder to write to, for example \"run1\". Empty: the output folder itself.")] string? folder = null,
        [Description(ExtractDescription)] JsonElement? extract = null,
        [Description("For folders: which archives, as a glob such as **/*.zip. Default: by kind.")] string? glob = null,
        [Description("error (default: stop at an existing file), skip, rename, or replace.")] string overwrite = "error",
        [Description("Refuse when the matched files add up to more, 1 to 107374182400 (100 GB). Default 1 GB.")] long maxTotalBytes = 1L << 30,
        [Description("At most this many archives, 1 to 5000.")] int maxArchives = 500) => Run(() =>
    {
        Clamp(maxArchives, 1, 5000, nameof(maxArchives));
        if (maxTotalBytes < 1 || maxTotalBytes > 100L << 30)
        {
            throw new ArgumentException("'maxTotalBytes' must be from 1 to 107374182400.");
        }
        OverwriteMode mode = overwrite?.Trim().ToLowerInvariant() switch
        {
            "error" or null or "" => OverwriteMode.Error,
            "skip" => OverwriteMode.Skip,
            "rename" => OverwriteMode.Rename,
            "replace" => OverwriteMode.Replace,
            _ => throw new ArgumentException("'overwrite' must be error, skip, rename or replace."),
        };
        string target = guard.OutputFolder(folder);
        (ExtractSpec spec, IReadOnlyList<string> files, bool cut) = Inputs(archives, extract, glob, maxArchives);
        ExtractConfig config = spec.Config with { FolderOutput = spec.Config.FolderOutput with { Overwrite = mode } };

        // Size first, from the directories only, so a mistake cannot fill the disk.
        using (FbmeManifest plan = engine.Run(config, files, FbmeOutputMode.Locations))
        {
            ulong total = (ulong)plan.Files.Where(f => f.Ok).Sum(f => (decimal)f.UncompressedSize);
            if (total > (ulong)maxTotalBytes)
            {
                throw new ArgumentException(
                    $"The matched files add up to {total} bytes, more than maxTotalBytes ({maxTotalBytes}). Narrow 'extract' " +
                    "or the archives, or, if the user agrees, raise maxTotalBytes.");
            }
        }

        Directory.CreateDirectory(target);
        using FbmeManifest manifest = engine.Run(config, files, FbmeOutputMode.Folder, outputDir: target);
        List<FbmeFileRecord> all = manifest.Files.ToList();
        List<FbmeFileRecord> written = all.Where(f => f.Ok && !string.IsNullOrEmpty(f.DiskPath)).ToList();
        List<FbmeFileRecord> failed = all.Where(f => !f.Ok).ToList();

        var warnings = new List<string>(spec.Warnings);
        if (cut) warnings.Add($"More than {maxArchives} archives matched; only the first {maxArchives} (by path) were read.");
        warnings.AddRange(KindWarnings(manifest));
        if (all.Count - written.Count - failed.Count > 0)
        {
            warnings.Add($"{all.Count - written.Count - failed.Count} files were skipped because they already exist (overwrite: skip).");
        }

        List<FileOut> shown = failed.Concat(written).Take(PerArchiveShown).Select(ToOut).ToList();
        return new ExtractOut(
            target, files.Count, written.Count, (ulong)written.Sum(f => (decimal)f.UncompressedSize), failed.Count, shown.Count,
            shown, PerArchive(manifest, files), warnings);
    });

    [McpServerTool(Name = "server_info", Title = "fbme version, license and folders", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The fbme version, whether its license lets it read archives, the folders this server may read, and the output " +
        "folder extract_files may write to (null: writing is off). Call it when a tool reports a license or path problem.")]
    public ServerInfoOut ServerInfo() => Run(() =>
    {
        FbmeLicenseInfo l = engine.Context.GetLicenseInfo();
        var license = new LicenseOut(
            l.State.ToString(), l.Usable, l.InGrace, l.ExpiringSoon,
            string.IsNullOrEmpty(l.Customer) ? null : l.Customer,
            l.ExpiresAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(l.ExpiresAt).UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null);
        return new ServerInfoOut(
            typeof(ArchiveTools).Assembly.GetName().Version?.ToString(3) ?? "", FbmeEngine.Version, license,
            guard.Roots, guard.Output, guard.Output is not null);
    });

    private (ExtractSpec Spec, IReadOnlyList<string> Files, bool Cut) Inputs(
        string[]? archives, JsonElement? extract, string? glob, int max)
    {
        // The default glob depends on the kind, so read the spec once to get it, then again with the real files.
        ExtractSpec first = FbmeEngine.ReadSpec(extract, archives ?? []);
        string defaultGlob = first.Config.Kind is ArchiveKind.Cab or ArchiveKind.CabWithZip or ArchiveKind.CabWithCab
            ? "**/*.cab"
            : "**/*.zip";
        (IReadOnlyList<string> files, bool cut) = guard.Expand(archives ?? [], string.IsNullOrWhiteSpace(glob) ? defaultGlob : glob, max);
        return (FbmeEngine.ReadSpec(extract, files), files, cut);
    }

    private FileOut ToOut(FbmeFileRecord f) => new(
        guard.Display(Local(f.SourceFile)), f.Path, f.UncompressedSize, f.CompressedSize, f.Method.ToString(),
        FbmeEngine.Time(f.ModifiedTime, f.ModifiedTimeIsUtc),
        string.IsNullOrEmpty(f.InnerArchive) ? null : f.InnerArchive,
        f.DirectlyReadable ? true : null,
        f.Ok ? null : f.Status.ToString(),
        FbmeEngine.Hint(f.Status),
        string.IsNullOrEmpty(f.DiskPath) ? null : guard.Output is { } o ? Path.GetRelativePath(o, f.DiskPath).Replace('\\', '/') : f.DiskPath);

    /// <summary>
    /// fbme reports archive paths with forward slashes on every platform; the inputs are full local paths
    /// (backslashes on Windows). This gives fbme's path in the local form, so the two compare equal.
    /// </summary>
    private static string Local(string fbmePath) =>
        Path.DirectorySeparatorChar == '\\' ? fbmePath.Replace('/', '\\') : fbmePath;

    /// <summary>
    /// One line per input archive: its matched files, and its status. fbme writes an archive record only for an
    /// archive (or inner archive) that was skipped or failed as a whole; every other archive is Ok.
    /// </summary>
    private List<ArchiveOut> PerArchive(FbmeManifest manifest, IReadOnlyList<string> inputs)
    {
        Dictionary<string, int> counts = manifest.Files
            .GroupBy(f => Local(f.SourceFile), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        List<FbmeFileRecord> failures = manifest.Records.Where(r => r.Type == FbmeRecordType.Archive).ToList();

        var list = new List<ArchiveOut>(inputs.Count);
        foreach (string input in inputs)
        {
            FbmeFileRecord? whole = failures.FirstOrDefault(r => Local(r.SourceFile) == input && string.IsNullOrEmpty(r.InnerArchive));
            FbmeStatus status = whole?.Status ?? FbmeStatus.Ok;
            list.Add(new ArchiveOut(guard.Display(input), status.ToString(), counts.GetValueOrDefault(input), FbmeEngine.Hint(status)));
        }
        foreach (FbmeFileRecord inner in failures.Where(r => !string.IsNullOrEmpty(r.InnerArchive)))
        {
            list.Add(new ArchiveOut($"{guard.Display(Local(inner.SourceFile))} > {inner.InnerArchive}", inner.Status.ToString(), 0, FbmeEngine.Hint(inner.Status)));
        }
        return list.Count <= PerArchiveShown
            ? list
            : list.OrderBy(a => a.Status == "Ok").ThenByDescending(a => a.Files).Take(PerArchiveShown).ToList();
    }

    private static IEnumerable<string> KindWarnings(FbmeManifest manifest)
    {
        int mismatched = manifest.Records.Count(r => r.Type == FbmeRecordType.Archive && r.Status == FbmeStatus.SkippedKindMismatch);
        if (mismatched > 0)
        {
            yield return $"{mismatched} archive(s) are another kind than extract.kind says and were skipped. Set kind to zip or cab.";
        }
    }

    private static string Normalize(string p) => p.Replace('\\', '/').TrimStart('/');

    /// <summary>A file name as a glob that matches only itself: *, ? and [ are put in brackets.</summary>
    internal static string EscapeGlob(string name)
    {
        var sb = new StringBuilder(name.Length + 8);
        foreach (char c in name)
        {
            if (c is '*' or '?' or '[' or ']')
            {
                sb.Append('[').Append(c).Append(']');
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>Text when the bytes look like text (UTF-8, or UTF-16 with a byte order mark); otherwise binary.</summary>
    internal static (string Encoding, string? Text, bool Binary) Decode(byte[] bytes, bool cut)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return ("utf-16le", Encoding.Unicode.GetString(bytes, 2, (bytes.Length - 2) & ~1), false);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return ("utf-16be", Encoding.BigEndianUnicode.GetString(bytes, 2, (bytes.Length - 2) & ~1), false);
        }
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        if (Array.IndexOf(bytes, (byte)0, start) >= 0)
        {
            return ("binary", null, true);
        }
        int end = bytes.Length;
        if (cut)
        {
            // Do not end inside a UTF-8 sequence: drop a partial character at the cut.
            int i = end - 1;
            while (i >= start && i > end - 4 && (bytes[i] & 0xC0) == 0x80) i--;
            if (i >= start && bytes[i] >= 0xC0) end = i;
        }
        string text = Encoding.UTF8.GetString(bytes, start, end - start);
        int bad = text.Count(c => c == '�');
        return bad * 20 > Math.Max(text.Length, 1) ? ("binary", null, true) : ("utf-8", text, false);
    }
}
