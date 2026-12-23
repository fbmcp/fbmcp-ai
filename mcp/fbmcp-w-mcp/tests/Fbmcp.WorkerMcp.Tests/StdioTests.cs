// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Fbmcp.WorkerMcp.Tests;

/// <summary>The real server process, spoken to over stdio the way an MCP client does.</summary>
public sealed class StdioTests
{
    [Fact]
    public async Task Lists_the_tools_and_answers_a_call_over_stdio()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = timeout.Token;
        using var server = new TestServer();
        string dll = Path.Combine(AppContext.BaseDirectory, "fbmcp-w-mcp.dll");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "fbmcp-w-mcp",
            Command = "dotnet",
            Arguments = [dll, "--root", server.Root, "--license-dir", server.Options.LicenseDir!],
        });
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Equal(
            ["get_workflow", "list_workflows", "preview_workflow", "run_workflow", "server_info", "validate_workflow", "workflow_help"],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools.Where(t => t.Name != "run_workflow"), t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.False(tools.Single(t => t.Name == "run_workflow").ProtocolTool.Annotations?.ReadOnlyHint);

        CallToolResult result = await client.CallToolAsync("validate_workflow", new Dictionary<string, object?>
        {
            ["workflow"] = Json.Of("""
                {"schemaVersion":10,"id":"stdio-check","extract":{"kind":"zip"},"parse":{"parser":"lines"},
                 "report":{"reporters":[{"type":"csv","path":"out.csv"}]}}
                """),
        }, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("stdio-check", text, StringComparison.Ordinal);
        Assert.Contains("\"ok\":true", text, StringComparison.Ordinal);
    }
}
