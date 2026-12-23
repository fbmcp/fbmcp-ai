// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text.Json.Nodes;
using Fbmcp.Config.Loading;
using Fbmcp.Config.Model;
using Fbmcp.Config.Validation;
using Fbmcp.Native;
using Fbmcp.Pipeline;

namespace Fbmcp.WorkerMcp;

/// <summary>--version and --check: quick answers for people and install scripts, without starting the server.</summary>
internal static class Commands
{
    public static int Run(ServerOptions.Command command, ServerOptions options, string serverVersion)
    {
        string? temp = null;
        try
        {
            var guard = new PathGuard(options);
            var licenses = new Licenses(options);
            using var engine = new WorkerEngine(options, licenses, guard);
            NativeVersions v = engine.Versions;
            Console.WriteLine($"fbmcp-w-mcp {serverVersion}, fbmcp-w {WorkerEngine.WorkerVersion}, fbme {v.Fbme}, fbmp {v.Fbmp}, fbmdr {v.Fbmdr}");
            if (command == ServerOptions.Command.Version)
            {
                return 0;
            }

            Console.WriteLine($"fbmdr features: {v.FbmdrFeatures}");
            foreach (LicenseOut l in licenses.All())
            {
                Console.WriteLine($"license {l.Product}: {l.State}{(l.Usable ? "" : " (not usable)")}{(l.ExpiresAt is { } e ? $", expires {e}" : "")}" +
                                  $"{(l.Reason is { } r ? $": {r}" : "")}");
            }
            Console.WriteLine($"roots: {string.Join(", ", guard.Roots)}");
            Console.WriteLine($"workflows: {engine.Store?.Directory ?? "none (inline workflows only)"}");
            Console.WriteLine($"output: {guard.Output ?? "none (run_workflow is off)"}");
            Console.WriteLine($"http reporter: {(options.AllowHttp ? "allowed" : "off")}, ${{env:...}}: {(options.AllowEnv ? "allowed" : "off")}");

            // Prove a run works end to end: a small ZIP, the pattern parser, a filter, and a JSON reporter.
            temp = Path.Combine(Path.GetTempPath(), $"fbmcp-w-mcp-check-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temp);
            string zip = Path.Combine(temp, "check.zip");
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("logs/app.log").Open());
                writer.Write("2024-05-01T12:00:00Z [INFO] main: started\n2024-05-01T12:00:01Z [ERROR] main: disk timeout\n");
            }
            string rows = Path.Combine(temp, "rows.ndjson");
            var workflow = new JsonObject
            {
                ["schemaVersion"] = 10,
                ["id"] = "check",
                ["extract"] = new JsonObject { ["kind"] = "zip", ["match"] = new JsonObject { ["extensions"] = new JsonArray(".log"), ["recursive"] = true } },
                ["parse"] = new JsonObject
                {
                    ["parser"] = "pattern",
                    ["settings"] = new JsonObject { ["pattern"] = "%{ts:iso8601} [%{level}] %{logger}: %{msg}" },
                    ["filter"] = new JsonObject { ["attribute"] = "level", ["equals"] = "ERROR" },
                },
                ["report"] = new JsonObject
                {
                    ["attributes"] = new JsonArray("level", "msg"),
                    ["reporters"] = new JsonArray(new JsonObject { ["type"] = "json", ["layout"] = "ndjson", ["path"] = rows }),
                },
            };
            LoadedConfig<WorkflowConfig> wf = engine.Load(workflow, temp);
            if (engine.Validate(wf).FirstOrDefault(i => i.Severity == IssueSeverity.Error) is { } issue)
            {
                Console.Error.WriteLine($"The test workflow is not valid: {issue}");
                return 1;
            }
            RunResult result = engine.Run(wf, [zip], Path.Combine(temp, "work"), CancellationToken.None, roots: [temp]);
            if (result.Status != RunStatus.Succeeded || result.Report?.RowsOut != 1)
            {
                Console.Error.WriteLine($"The test run did not work ({result.Status}): {result.Error ?? string.Join("; ", result.Files.Select(f => f.Error).OfType<string>())}");
                return 1;
            }
            Console.WriteLine("run: ok");
            return 0;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or DllNotFoundException or IOException
                                      or UnauthorizedAccessException or EntryPointNotFoundException
                                      or Fbme.FbmeException or Fbmp.FbmpException or Fbmdr.FbmdrException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        finally
        {
            if (temp is not null)
            {
                try
                {
                    Directory.Delete(temp, recursive: true);
                }
                catch (IOException)
                {
                    // A leftover temp folder is harmless.
                }
            }
        }
    }
}
