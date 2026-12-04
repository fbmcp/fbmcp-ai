// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Fbmcp.FbmdrMcp.Tests;

/// <summary>The real server process, spoken to over stdio the way an MCP client does.</summary>
public sealed class StdioTests
{
    [Fact]
    public async Task Lists_the_tools_and_answers_a_call_over_stdio()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = timeout.Token;
        using var server = new TestServer();
        string dll = Path.Combine(AppContext.BaseDirectory, "fbmdr-mcp.dll");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "fbmdr-mcp",
            Command = "dotnet",
            Arguments = [dll, "--root", server.Root],
            EnvironmentVariables = new Dictionary<string, string?> { ["FBMDR_LICENSE"] = TestLicense.Token },
        });
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Equal(
            ["check_config", "list_reporters", "preview_report", "run_report", "server_info"],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools.Where(t => t.Name != "run_report"), t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.False(tools.Single(t => t.Name == "run_report").ProtocolTool.Annotations?.ReadOnlyHint);

        CallToolResult result = await client.CallToolAsync("preview_report", new Dictionary<string, object?>
        {
            ["config"] = Json.Of("""{"input":{"fields":[{"name":"id","type":"int64"},{"name":"msg"}]}}"""),
            ["text"] = """{"id":7,"msg":"hello from stdio"}""",
        }, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("hello from stdio", text, StringComparison.Ordinal);
    }
}
