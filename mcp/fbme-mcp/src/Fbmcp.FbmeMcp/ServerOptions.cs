// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.FbmeMcp;

/// <summary>The server's settings, all from the command line. The MCP client starts the server with them.</summary>
internal sealed record ServerOptions
{
    /// <summary>Folders the tools may read archives from. Empty: the current folder.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary>The only folder extract_files may write to. Null: writing is off.</summary>
    public string? Output { get; init; }

    /// <summary>libfbme, as a file or a folder. Null: the copy next to the server.</summary>
    public string? FbmeLibrary { get; init; }

    /// <summary>A file with the fbme license token. Null: fbme's own search (FBME_LICENSE, FBME_LICENSE_FILE, fbme.lic).</summary>
    public string? LicenseFile { get; init; }

    /// <summary>The token itself. For tests; not a command-line option, so it never shows in process lists.</summary>
    public string? LicenseText { get; init; }

    public const string Usage = """
        fbme-mcp: an MCP server (stdio) for listing, reading and extracting files in ZIP and CAB archives with fbme.

        Usage: fbme-mcp [options]

          --root <folder>         A folder the tools may read archives from. Repeat for more. Default: the current folder.
          --output <folder>       The only folder extract_files may write to. Without it, extract_files is off.
          --fbme-library <path>   libfbme to use (file or folder). Default: the copy next to fbme-mcp.
          --license-file <file>   The fbme license file. Default: FBME_LICENSE, FBME_LICENSE_FILE, then fbme.lic.
          --check                 Print the fbme version, the license state and the folders, list a test archive,
                                  then exit. Exit code 0 only if fbme can read archives.
          --version               Print the versions and exit.
          --help                  Print this help and exit.
        """;

    /// <summary>What the command line asks for besides running the server.</summary>
    public enum Command
    {
        Serve,
        Check,
        Version,
        Help,
    }

    public static (ServerOptions Options, Command Command) Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var roots = new List<string>();
        string? output = null;
        string? library = null;
        string? license = null;
        Command command = Command.Serve;

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "--root": roots.Add(Value(args, ref i, a)); break;
                case "--output": output = Value(args, ref i, a); break;
                case "--fbme-library": library = Value(args, ref i, a); break;
                case "--license-file": license = Value(args, ref i, a); break;
                case "--check": command = Command.Check; break;
                case "--version": command = Command.Version; break;
                case "--help" or "-h": command = Command.Help; break;
                default: throw new ArgumentException($"Unknown option '{a}'. See --help.");
            }
        }

        return (new ServerOptions
        {
            Roots = roots,
            Output = output,
            FbmeLibrary = library,
            LicenseFile = license,
        }, command);
    }

    private static string Value(IReadOnlyList<string> args, ref int i, string name)
    {
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"{name} needs a value.");
        }
        return args[++i];
    }
}
