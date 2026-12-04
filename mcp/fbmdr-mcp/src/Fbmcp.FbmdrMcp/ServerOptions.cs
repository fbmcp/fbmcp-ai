// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.FbmdrMcp;

/// <summary>The server's settings, all from the command line. The MCP client starts the server with them.</summary>
internal sealed record ServerOptions
{
    /// <summary>Folders the tools may read input from. Empty: the current folder.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary>The only folder run_report may write to. Null: writing is off.</summary>
    public string? Output { get; init; }

    /// <summary>libfbmdr, as a file or a folder. Null: the copy next to the server.</summary>
    public string? FbmdrLibrary { get; init; }

    /// <summary>A file with the fbmdr license token. Null: fbmdr's own search (FBMDR_LICENSE, FBMDR_LICENSE_FILE, fbmdr.lic).</summary>
    public string? LicenseFile { get; init; }

    /// <summary>The token itself. For tests; not a command-line option, so it never shows in process lists.</summary>
    public string? LicenseText { get; init; }

    /// <summary>Let run_report use the http reporter, which sends rows to any URL in the config.</summary>
    public bool AllowHttp { get; init; }

    /// <summary>Let configs use ${env:NAME}, which puts environment variables into the report.</summary>
    public bool AllowEnv { get; init; }

    public const string Usage = """
        fbmdr-mcp: an MCP server (stdio) for previewing and writing fbmdr reports from JSON and NDJSON.

        Usage: fbmdr-mcp [options]

          --root <folder>          A folder the tools may read input from. Repeat for more. Default: the current folder.
          --output <folder>        The only folder run_report may write to. Without it, run_report is off.
          --allow-http             Let run_report use the http reporter (it sends rows to the URL in the config).
          --allow-env              Let configs use ${env:NAME} (it puts environment variables into reports).
          --fbmdr-library <path>   libfbmdr to use (file or folder). Default: the copy next to fbmdr-mcp.
          --license-file <file>    The fbmdr license file. Default: FBMDR_LICENSE, FBMDR_LICENSE_FILE, then fbmdr.lic.
          --check                  Print the fbmdr version, the license state, its reporters and the folders, run a
                                   test report, then exit. Exit code 0 only if fbmdr works.
          --version                Print the versions and exit.
          --help                   Print this help and exit.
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
        bool allowHttp = false, allowEnv = false;
        Command command = Command.Serve;

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "--root": roots.Add(Value(args, ref i, a)); break;
                case "--output": output = Value(args, ref i, a); break;
                case "--fbmdr-library": library = Value(args, ref i, a); break;
                case "--license-file": license = Value(args, ref i, a); break;
                case "--allow-http": allowHttp = true; break;
                case "--allow-env": allowEnv = true; break;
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
            FbmdrLibrary = library,
            LicenseFile = license,
            AllowHttp = allowHttp,
            AllowEnv = allowEnv,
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
