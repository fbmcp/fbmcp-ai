// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Enumeration;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Fbmcp.WorkerMcp;

/// <summary>
/// Keeps every file the tools read inside the roots given at start, and every file they write inside the output
/// folder. Paths are compared after resolving symbolic links, so a link cannot lead outside them.
/// </summary>
internal sealed class PathGuard
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public PathGuard(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        IReadOnlyList<string> roots = options.Roots.Count > 0 ? options.Roots : [Directory.GetCurrentDirectory()];
        var resolved = new List<string>();
        foreach (string r in roots)
        {
            string full = RealPath(r);
            if (!Directory.Exists(full))
            {
                throw new ArgumentException($"--root '{r}' is not a folder.");
            }
            resolved.Add(Path.TrimEndingDirectorySeparator(full));
        }
        Roots = resolved;

        if (!string.IsNullOrWhiteSpace(options.Output))
        {
            Directory.CreateDirectory(options.Output);
            Output = Path.TrimEndingDirectorySeparator(RealPath(options.Output));
        }
    }

    /// <summary>The folder run_workflow may write to, resolved. Null: writing is off.</summary>
    public string? Output { get; }

    /// <summary>
    /// A folder inside the output folder for one report. <paramref name="name"/> is relative to the output folder;
    /// empty means the output folder itself. Throws when writing is off or the name leads outside.
    /// </summary>
    public string OutputFolder(string? name)
    {
        if (Output is null)
        {
            throw new InvalidOperationException(
                "Writing is off: this server was started without --output, so run_workflow cannot write files. " +
                "Use check_config or preview_report, or ask the user to add --output <folder> to the server's settings.");
        }
        string sub = string.IsNullOrWhiteSpace(name) ? "." : name.Trim();
        if (Path.IsPathRooted(sub))
        {
            throw new ArgumentException($"'{name}' must be a folder name relative to the output folder ({Output}).");
        }
        string full = RealPath(Path.Combine(Output, sub));
        if (!IsUnder(full, Output))
        {
            throw new ArgumentException($"'{name}' leads outside the output folder ({Output}).");
        }
        return full;
    }

    /// <summary>The allowed folders, resolved. The first one is where relative paths start.</summary>
    public IReadOnlyList<string> Roots { get; }

    /// <summary>
    /// The full, resolved path of a file inside the roots. Relative paths start at the first root.
    /// Throws <see cref="ArgumentException"/> for a path outside the roots or a missing file.
    /// </summary>
    public string File(string path)
    {
        string full = Resolve(path);
        if (!System.IO.File.Exists(full))
        {
            throw new ArgumentException($"'{path}' is not a file.");
        }
        return full;
    }

    /// <summary>
    /// Turns paths into files: a file stays itself, a folder becomes its files that match <paramref name="glob"/>
    /// (default every file, in every subfolder), and a path with * or ? is matched as a glob. Sorted, without
    /// duplicates, at most <paramref name="max"/>; <c>Cut</c> says more were found.
    /// </summary>
    public (IReadOnlyList<string> Files, bool Cut) Expand(IReadOnlyList<string> paths, string? glob, int max)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("'paths' needs at least one file or folder.");
        }
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string p in paths)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                throw new ArgumentException("'paths' has an empty entry.");
            }
            int wildcard = p.IndexOfAny(['*', '?']);
            if (wildcard >= 0)
            {
                int cut = p.LastIndexOfAny(['/', '\\'], wildcard);
                string folder = cut < 0 ? "." : p[..cut];
                AddMatches(files, Resolve(folder), p[(cut + 1)..], p);
                continue;
            }

            string full = Resolve(p);
            if (Directory.Exists(full))
            {
                AddMatches(files, full, string.IsNullOrWhiteSpace(glob) ? "**/*" : glob, p);
            }
            else if (System.IO.File.Exists(full))
            {
                files.Add(full);
            }
            else
            {
                throw new ArgumentException($"'{p}' does not exist.");
            }
        }
        if (files.Count == 0)
        {
            throw new ArgumentException("No files matched.");
        }
        return (files.Take(max).ToList(), files.Count > max);
    }

    /// <summary>A path as the caller should see it: relative to its root when it is inside one.</summary>
    public string Display(string full)
    {
        foreach (string root in Roots)
        {
            if (IsUnder(full, root))
            {
                return Path.GetRelativePath(root, full).Replace('\\', '/');
            }
        }
        return full;
    }

    private void AddMatches(SortedSet<string> files, string folder, string pattern, string asked)
    {
        if (!Directory.Exists(folder))
        {
            throw new ArgumentException($"'{asked}': the folder does not exist.");
        }
        var matcher = new Matcher(PathComparison == StringComparison.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        matcher.AddInclude(pattern);
        foreach (FilePatternMatch m in matcher.Match(folder, FilesBelow(folder)).Files)
        {
            // A file link may point anywhere: keep only what resolves inside a root.
            string real = RealPath(Path.Combine(folder, m.Path));
            if (IsInsideRoots(real) && System.IO.File.Exists(real))
            {
                files.Add(real);
            }
        }
    }

    /// <summary>
    /// Every file below a folder, relative to it. Linked folders are not entered (they may lead outside the roots,
    /// or in a circle), and folders that cannot be read are skipped.
    /// </summary>
    private static FileSystemEnumerable<string> FilesBelow(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var walk = new FileSystemEnumerable<string>(
            folder, (ref FileSystemEntry e) => Path.GetRelativePath(folder, e.ToFullPath()), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
            ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
        return walk;
    }

    private string Resolve(string path)
    {
        string combined = Path.IsPathRooted(path) ? path : Path.Combine(Roots[0], path);
        string real = RealPath(combined);
        if (!IsInsideRoots(real))
        {
            throw new ArgumentException(
                $"'{path}' is outside the folders this server may read ({string.Join(", ", Roots)}). " +
                "Start the server with another --root to allow it.");
        }
        return real;
    }

    private bool IsInsideRoots(string full) => Roots.Any(root => IsUnder(full, root));

    private static bool IsUnder(string full, string root) =>
        full.Equals(root, PathComparison) ||
        (full.StartsWith(root, PathComparison) && full.Length > root.Length &&
         (full[root.Length] == Path.DirectorySeparatorChar || full[root.Length] == Path.AltDirectorySeparatorChar)) ||
        // A root such as "/" already ends with a separator.
        (Path.EndsInDirectorySeparator(root) && full.StartsWith(root, PathComparison));

    /// <summary>The full path with every symbolic link resolved, also in parent folders. Missing parts are kept as written.</summary>
    internal static string RealPath(string path) => RealPath(Path.GetFullPath(path), 0);

    private static string RealPath(string full, int depth)
    {
        if (depth > 40)
        {
            throw new ArgumentException($"'{full}': too many symbolic links.");
        }
        string root = Path.GetPathRoot(full) ?? "";
        string current = root;
        string[] parts = full[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                string rest = string.Join(Path.DirectorySeparatorChar, parts[(i + 1)..]);
                string next = rest.Length == 0 ? target.FullName : Path.Combine(target.FullName, rest);
                return RealPath(Path.GetFullPath(next), depth + 1);
            }
        }
        return current;
    }
}
