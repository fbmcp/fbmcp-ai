// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmdrMcp;
using Fbmcp.FbmdrMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmdr-mcp");
}
catch (InvalidOperationException e)
{
    await Console.Error.WriteLineAsync($"fbmdr-mcp: {e.Message}").ConfigureAwait(false);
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
builder.Services.AddSingleton<FbmdrEngine>();

builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "fbmdr-mcp", Title = "fbmdr reporter", Version = serverVersion };
        o.ServerInstructions =
            "Turns JSON and NDJSON into typed rows and writes them as CSV, JSON, Excel, SQLite or DuckDB with fbmdr, fbmcp's " +
            "reporter. Use it to write or check an fbmdr config, or the \"report\" section of an fbmcp workflow (that section " +
            "is an fbmdr config without 'input'). Order: list_reporters, check_config, preview_report on sample input, then " +
            "run_report. run_report writes files and works only when the server has an output folder (server_info); the http " +
            "reporter sends rows to a URL and is off unless the user allowed it. Only files in the allowed folders can be read.";
    })
    .WithStdioServerTransport()
    .WithTools<ReportTools>();

IHost host = builder.Build();
try
{
    // Fail at start, not at the first tool call, when a --root or --output is wrong.
    _ = host.Services.GetRequiredService<PathGuard>();
}
catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
{
    await Console.Error.WriteLineAsync($"fbmdr-mcp: {e.Message}").ConfigureAwait(false);
    return 2;
}
await host.RunAsync().ConfigureAwait(false);
return 0;
