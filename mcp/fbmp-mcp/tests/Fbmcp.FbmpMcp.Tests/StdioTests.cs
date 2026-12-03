// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Fbmcp.FbmpMcp.Tests;

/// <summary>The real server process, spoken to over stdio the way an MCP client does.</summary>
public sealed class StdioTests
{
    [Fact]
    public async Task Lists_the_tools_and_answers_a_call_over_stdio()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = timeout.Token;
        using var server = new TestServer();
        string dll = Path.Combine(AppContext.BaseDirectory, "fbmp-mcp.dll");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "fbmp-mcp",
            Command = "dotnet",
            Arguments = [dll, "--root", server.Root],
            EnvironmentVariables = new Dictionary<string, string?> { ["FBMP_LICENSE"] = TestLicense.Token },
        });
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Equal(
            ["check_parse", "count_matches", "list_parsers", "parse_files", "server_info", "try_parser"],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));

        CallToolResult result = await client.CallToolAsync("try_parser", new Dictionary<string, object?>
        {
            ["parse"] = JsonDocument.Parse("""{ "parser": "logfmt" }""").RootElement,
            ["text"] = "ts=2024-05-01T12:00:00Z level=warn msg=\"disk almost full\"\n",
        }, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("disk almost full", text, StringComparison.Ordinal);
        Assert.Contains("2024-05-01T12:00:00Z", text, StringComparison.Ordinal);
    }
}
