// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using Fbme;

namespace Fbmcp.FbmeMcp;

/// <summary>--version and --check: quick answers for people and install scripts, without starting the server.</summary>
internal static class Commands
{
    public static int Run(ServerOptions.Command command, ServerOptions options, string serverVersion)
    {
        try
        {
            Console.WriteLine($"fbme-mcp {serverVersion}, fbme {FbmeEngine.Version}");
            if (command == ServerOptions.Command.Version)
            {
                return 0;
            }

            var guard = new PathGuard(options);
            using var engine = new FbmeEngine(options);
            FbmeLicenseInfo license = engine.Context.GetLicenseInfo();
            Console.WriteLine($"license: {license.State}{(license.Usable ? " (usable)" : " (not usable)")}" +
                              (string.IsNullOrEmpty(license.Customer) ? "" : $", customer {license.Customer}"));
            Console.WriteLine($"roots: {string.Join(", ", guard.Roots)}");
            Console.WriteLine($"output: {guard.Output ?? "none (extract_files is off)"}");

            // The license is checked again for each request: prove a request works end to end.
            string zip = Path.Combine(Path.GetTempPath(), $"fbme-mcp-check-{Guid.NewGuid():N}.zip");
            try
            {
                using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
                using (var w = new StreamWriter(z.CreateEntry("check/fbme.log").Open()))
                {
                    w.Write("fbme-mcp check\n");
                }
                var config = new ExtractConfig { Match = new MatchConfig { Recursive = true } };
                using FbmeManifest m = engine.Run(config, [zip], FbmeOutputMode.Locations);
                if (m.Files.Count(f => f.Ok) != 1)
                {
                    Console.Error.WriteLine("fbme could not list a test archive.");
                    return 1;
                }
            }
            finally
            {
                File.Delete(zip);
            }
            Console.WriteLine("list: ok");
            return 0;
        }
        catch (Exception e) when (e is ArgumentException or FbmeException or DllNotFoundException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
