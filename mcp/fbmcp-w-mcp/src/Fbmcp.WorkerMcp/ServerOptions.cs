// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.WorkerMcp;

/// <summary>The server's settings, all from the command line. The MCP client starts the server with them.</summary>
internal sealed record ServerOptions
{
    /// <summary>Folders the tools may read archives from. Empty: the current folder.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary>An fbmcp-w workflows folder (an instance's workflowsDir). Null: only workflows given inline.</summary>
    public string? Workflows { get; init; }

    /// <summary>The only folder run_workflow may write to. Null: writing is off.</summary>
    public string? Output { get; init; }

    /// <summary>The folder with fbmcp-w.lic, fbme.lic, fbmp.lic and fbmdr.lic. Null: fbmcp-w's own search.</summary>
    public string? LicenseDir { get; init; }

    /// <summary>The instance id put on every row (the "instance" column).</summary>
    public string InstanceId { get; init; } = DefaultInstanceId;

    /// <summary>Let run_workflow use the http reporter, which sends rows to any URL in the workflow.</summary>
    public bool AllowHttp { get; init; }

    /// <summary>Let workflows use ${env:NAME}, which puts environment variables into the run.</summary>
    public bool AllowEnv { get; init; }

    public const string DefaultInstanceId = "fbmcp-w-mcp";

    public const string Usage = """
        fbmcp-w-mcp: an MCP server (stdio) for checking, previewing and running fbmcp-w workflows on local archives.

        Usage: fbmcp-w-mcp [options]

          --root <folder>          A folder the tools may read archives from. Repeat for more. Default: the current folder.
          --workflows <folder>     An fbmcp-w workflows folder, to list, read and check its workflows. Never written.
          --output <folder>        The only folder run_workflow may write to. Without it, run_workflow is off.
          --license-dir <folder>   The folder with fbmcp-w.lic, fbme.lic, fbmp.lic and fbmdr.lic. Default: fbmcp-w's own search
                                   (FBMCP_W_LICENSE, FBMCP_W_LICENSE_FILE, ./licenses/, FBME_LICENSE*, FBMP_LICENSE*).
          --instance-id <id>       The instance id on every row. Default: fbmcp-w-mcp.
          --allow-http             Let run_workflow use the http reporter (it sends rows to the URL in the workflow).
          --allow-env              Let workflows use ${env:NAME} (it puts environment variables into the run).
          --check                  Print the versions, licenses and folders, run a test workflow, then exit.
                                   Exit code 0 only if a workflow runs.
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
        string? workflows = null, output = null, licenseDir = null;
        string instanceId = DefaultInstanceId;
        bool allowHttp = false, allowEnv = false;
        Command command = Command.Serve;

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "--root": roots.Add(Value(args, ref i, a)); break;
                case "--workflows": workflows = Value(args, ref i, a); break;
                case "--output": output = Value(args, ref i, a); break;
                case "--license-dir": licenseDir = Value(args, ref i, a); break;
                case "--instance-id": instanceId = Value(args, ref i, a); break;
                case "--allow-http": allowHttp = true; break;
                case "--allow-env": allowEnv = true; break;
                case "--check": command = Command.Check; break;
                case "--version": command = Command.Version; break;
                case "--help" or "-h": command = Command.Help; break;
                default: throw new ArgumentException($"Unknown option '{a}'. See --help.");
            }
        }
        if (!Fbmcp.Config.Validation.ConfigValidator.InstanceIdPattern().IsMatch(instanceId))
        {
            throw new ArgumentException($"--instance-id '{instanceId}' must be letters, digits, '.', '_' or '-'.");
        }

        return (new ServerOptions
        {
            Roots = roots,
            Workflows = workflows,
            Output = output,
            LicenseDir = licenseDir,
            InstanceId = instanceId,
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
