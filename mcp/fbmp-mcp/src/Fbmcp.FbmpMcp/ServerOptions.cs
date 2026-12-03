// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.FbmpMcp;

/// <summary>The server's settings, all from the command line. The MCP client starts the server with them.</summary>
internal sealed record ServerOptions
{
    /// <summary>Folders the tools may read. Empty: the current folder.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary>fbmp parser plugin files or folders, loaded at start. Tools cannot load plugins.</summary>
    public IReadOnlyList<string> Plugins { get; init; } = [];

    /// <summary>libfbmp, as a file or a folder. Null: the copy next to the server.</summary>
    public string? FbmpLibrary { get; init; }

    /// <summary>A file with the fbmp license token. Null: fbmp's own search (FBMP_LICENSE, FBMP_LICENSE_FILE, fbmp.lic).</summary>
    public string? LicenseFile { get; init; }

    /// <summary>The token itself. For tests; not a command-line option, so it never shows in process lists.</summary>
    public string? LicenseText { get; init; }

    public const string Usage = """
        fbmp-mcp: an MCP server (stdio) for trying fbmp parsers and filters on local log files.

        Usage: fbmp-mcp [options]

          --root <folder>         A folder the tools may read. Repeat for more. Default: the current folder.
          --plugin <file|folder>  An fbmp parser plugin to load at start. Repeat for more.
          --fbmp-library <path>   libfbmp to use (file or folder). Default: the copy next to fbmp-mcp.
          --license-file <file>   The fbmp license file. Default: FBMP_LICENSE, FBMP_LICENSE_FILE, then fbmp.lic.
          --check                 Print the fbmp version, the license state and the roots, then exit.
                                  Exit code 0 only if fbmp can parse.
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
        var plugins = new List<string>();
        string? library = null;
        string? license = null;
        Command command = Command.Serve;

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "--root": roots.Add(Value(args, ref i, a)); break;
                case "--plugin": plugins.Add(Value(args, ref i, a)); break;
                case "--fbmp-library": library = Value(args, ref i, a); break;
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
            Plugins = plugins,
            FbmpLibrary = library,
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
