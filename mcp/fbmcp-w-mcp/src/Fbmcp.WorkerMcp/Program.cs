// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.WorkerMcp;
using Fbmcp.WorkerMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-w-mcp");
}
catch (InvalidOperationException e)
{
    await Console.Error.WriteLineAsync($"fbmcp-w-mcp: {e.Message}").ConfigureAwait(false);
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
builder.Services.AddSingleton<Licenses>();
builder.Services.AddSingleton<WorkerEngine>();

builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "fbmcp-w-mcp", Title = "fbmcp-w workflows", Version = serverVersion };
        o.ServerInstructions =
            "Checks, previews and runs fbmcp-w workflows on local ZIP and CAB archives: fbme extracts the files, fbmp parses " +
            "and filters them, fbmdr reports the rows. Use it to write a whole workflow and see what it finds. Order: " +
            "workflow_help, validate_workflow until ok, preview_workflow on a few archives until the rows look right, then " +
            "run_workflow. run_workflow writes files and works only when the server has an output folder (server_info); the " +
            "http reporter is off unless the user allowed it. Only archives in the allowed folders can be read. For one " +
            "section at a time, fbme-mcp (extract), fbmp-mcp (parse) and fbmdr-mcp (report) go deeper.";
    })
    .WithStdioServerTransport()
    .WithTools<WorkflowTools>();

IHost host = builder.Build();
try
{
    // Fail at start, not at the first tool call, when a folder option is wrong.
    _ = host.Services.GetRequiredService<WorkerEngine>();
}
catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
{
    await Console.Error.WriteLineAsync($"fbmcp-w-mcp: {e.Message}").ConfigureAwait(false);
    return 2;
}
await host.RunAsync().ConfigureAwait(false);
return 0;
