// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmeMcp;
using Fbmcp.FbmeMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbme-mcp");
}
catch (InvalidOperationException e)
{
    await Console.Error.WriteLineAsync($"fbme-mcp: {e.Message}").ConfigureAwait(false);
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
    LibraryLocation.Use(options.FbmeLibrary);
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
builder.Services.AddSingleton<FbmeEngine>();

builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "fbme-mcp", Title = "fbme extractor", Version = serverVersion };
        o.ServerInstructions =
            "Lists, reads and extracts files in ZIP and CAB archives (also archives inside archives) with fbme, fbmcp's " +
            "extractor. Use it to see what log archives hold, to read a log inside one, and to write or check the " +
            "\"extract\" section of an fbmcp workflow config: list_files, read_file and extract_files take 'extract', the " +
            "same object as that section. Start with list_files without 'extract' to see everything, then narrow it. " +
            "extract_files writes files and works only when the server has an output folder (server_info); ask the user " +
            "before extracting large amounts. Only archives in the allowed folders can be read.";
    })
    .WithStdioServerTransport()
    .WithTools<ArchiveTools>();

IHost host = builder.Build();
try
{
    // Fail at start, not at the first tool call, when a --root or --output is wrong.
    _ = host.Services.GetRequiredService<PathGuard>();
    _ = host.Services.GetRequiredService<FbmeEngine>();
}
catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
{
    await Console.Error.WriteLineAsync($"fbme-mcp: {e.Message}").ConfigureAwait(false);
    return 2;
}
await host.RunAsync().ConfigureAwait(false);
return 0;
