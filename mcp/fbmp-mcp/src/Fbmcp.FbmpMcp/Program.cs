// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmpMcp;
using Fbmcp.FbmpMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmp-mcp");
}
catch (InvalidOperationException e)
{
    await Console.Error.WriteLineAsync($"fbmp-mcp: {e.Message}").ConfigureAwait(false);
    return 2;
}

ServerOptions options;
ServerOptions.Command command;
try
{
    (options, command) = ServerOptions.Parse(args);
}
catch (ArgumentException e)
{
    await Console.Error.WriteLineAsync(e.Message).ConfigureAwait(false);
    return 2;
}

string serverVersion = typeof(ServerOptions).Assembly.GetName().Version?.ToString(3) ?? "";
if (command == ServerOptions.Command.Help)
{
    Console.WriteLine(ServerOptions.Usage);
    return 0;
}

try
{
    LibraryLocation.Use(options.FbmpLibrary);
}
catch (ArgumentException e)
{
    await Console.Error.WriteLineAsync(e.Message).ConfigureAwait(false);
    return 2;
}

if (command != ServerOptions.Command.Serve)
{
    return Commands.Run(command, options, serverVersion);
}

// stdout carries the MCP messages, so every log line goes to stderr.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,
    DisableDefaults = false,
});
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<PathGuard>();
builder.Services.AddSingleton<FbmpEngine>();

builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "fbmp-mcp", Title = "fbmp parser", Version = serverVersion };
        o.ServerInstructions =
            "Tries fbmp, fbmcp's log parser, on local log files. Use it to write or fix the \"parse\" section of an fbmcp " +
            "workflow config, or to answer questions about log files directly. Every tool takes 'parse', the same object as " +
            "the workflow's parse section. Start with list_parsers, then try_parser on a few lines until the records look " +
            "right (time set, attributes named, few malformed), then parse_files or count_matches on whole files. Only " +
            "files in the allowed folders (server_info) can be read.";
    })
    .WithStdioServerTransport()
    .WithTools<ParserTools>()
    .WithTools<ParseTools>()
    .WithTools<RuleTools>();

IHost host = builder.Build();
try
{
    // Fail at start, not at the first tool call, when a --root or --plugin is wrong.
    _ = host.Services.GetRequiredService<PathGuard>();
    _ = host.Services.GetRequiredService<FbmpEngine>();
}
catch (Exception e) when (e is ArgumentException or Fbmp.FbmpException or DllNotFoundException or InvalidOperationException)
{
    await Console.Error.WriteLineAsync($"fbmp-mcp: {e.Message}").ConfigureAwait(false);
    return 2;
}
await host.RunAsync().ConfigureAwait(false);
return 0;
