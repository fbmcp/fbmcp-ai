// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using Fbmdr;

namespace Fbmcp.FbmdrMcp;

/// <summary>--version and --check: quick answers for people and install scripts, without starting the server.</summary>
internal static class Commands
{
    public static int Run(ServerOptions.Command command, ServerOptions options, string serverVersion)
    {
        try
        {
            using var engine = new FbmdrEngine(options);
            Console.WriteLine($"fbmdr-mcp {serverVersion}, fbmdr {engine.Version}");
            if (command == ServerOptions.Command.Version)
            {
                return 0;
            }

            var guard = new PathGuard(options);
            Console.WriteLine($"features: {engine.Features}");
            FbmdrLicenseInfo license = engine.License();
            Console.WriteLine($"license: {license.State}{(license.Usable ? " (usable)" : " (not usable)")}" +
                              (string.IsNullOrEmpty(license.Customer) ? "" : $", customer {license.Customer}"));
            Console.WriteLine($"reporters: {string.Join(", ", engine.ReporterTypes().Order(StringComparer.Ordinal))}");
            Console.WriteLine($"roots: {string.Join(", ", guard.Roots)}");
            Console.WriteLine($"output: {guard.Output ?? "none (run_report is off)"}");
            Console.WriteLine($"http reporter: {(options.AllowHttp ? "allowed" : "off")}, ${{env:...}}: {(options.AllowEnv ? "allowed" : "off")}");

            // Prove a report works end to end, with the same reporter preview_report uses.
            const string config = """{"input":{"fields":[{"name":"id","type":"int64"},{"name":"msg"}]},"reporters":[]}""";
            JsonObject obj = engine.ReadConfig(System.Text.Json.JsonDocument.Parse(config).RootElement);
            string id = PreviewReporter.Begin(10);
            obj["reporters"] = new JsonArray(new JsonObject { ["type"] = PreviewReporter.TypeName, ["id"] = id });
            byte[] input = """[{"id":1,"msg":"a"},{"id":"2","msg":"b"}]"""u8.ToArray();
            RunResult result = engine.Run(
                obj.ToJsonString(), ctx => ctx.ReportBuffer(input),
                ctx => ctx.RegisterReporter<PreviewReporter>(PreviewReporter.TypeName));
            PreviewCollector rows = PreviewReporter.End(id);
            if (result.Stats.RowsOut != 2 || rows.Rows.Count != 2)
            {
                Console.Error.WriteLine("fbmdr could not report a test input.");
                return 1;
            }
            Console.WriteLine("report: ok");
            return 0;
        }
        catch (Exception e) when (e is ArgumentException or FbmdrException or DllNotFoundException or InvalidOperationException or IOException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
