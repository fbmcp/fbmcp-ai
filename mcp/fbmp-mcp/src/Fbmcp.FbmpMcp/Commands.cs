// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmp;

namespace Fbmcp.FbmpMcp;

/// <summary>--version and --check: quick answers for people and install scripts, without starting the server.</summary>
internal static class Commands
{
    public static int Run(ServerOptions.Command command, ServerOptions options, string serverVersion)
    {
        try
        {
            string fbmp = FbmpEngine.Version;
            Console.WriteLine($"fbmp-mcp {serverVersion}, fbmp {fbmp}");
            if (command == ServerOptions.Command.Version)
            {
                return 0;
            }

            var guard = new PathGuard(options);
            using var engine = new FbmpEngine(options);
            FbmpLicenseInfo license = engine.Context.GetLicenseInfo();
            Console.WriteLine($"license: {license.State}{(license.Usable ? " (usable)" : " (not usable)")}" +
                              (string.IsNullOrEmpty(license.Customer) ? "" : $", customer {license.Customer}"));
            Console.WriteLine($"roots: {string.Join(", ", guard.Roots)}");
            if (engine.PluginParsers.Count > 0)
            {
                Console.WriteLine($"plugin parsers: {string.Join(", ", engine.PluginParsers)}");
            }

            // The license is checked again when a session is made: prove a parse works end to end.
            using var session = new FbmpSession(engine.Context, "lines");
            using FbmpResults results = session.ParseMemory("check", "fbmp-mcp check\n"u8.ToArray());
            if (results.Status != FbmpStatus.Ok || results.Count != 1)
            {
                Console.Error.WriteLine($"fbmp could not parse a test line ({results.Status}).");
                return 1;
            }
            Console.WriteLine("parse: ok");
            return 0;
        }
        catch (FbmpException e) when (e.Status is FbmpStatus.LicenseMissing or FbmpStatus.LicenseInvalid or FbmpStatus.LicenseExpired)
        {
            Console.Error.WriteLine(FbmpEngine.LicenseMessage(e.Status));
            return 1;
        }
        catch (Exception e) when (e is ArgumentException or FbmpException or DllNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
