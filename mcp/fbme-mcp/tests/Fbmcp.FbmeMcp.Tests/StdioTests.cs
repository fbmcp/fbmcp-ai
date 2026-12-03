// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Fbmcp.FbmeMcp.Tests;

/// <summary>The real server process, spoken to over stdio the way an MCP client does.</summary>
public sealed class StdioTests
{
    [Fact]
    public async Task Lists_the_tools_and_answers_a_call_over_stdio()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = timeout.Token;
        using var server = new TestServer();
        string dll = Path.Combine(AppContext.BaseDirectory, "fbme-mcp.dll");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "fbme-mcp",
            Command = "dotnet",
            Arguments = [dll, "--root", server.Root],
            EnvironmentVariables = new Dictionary<string, string?> { ["FBME_LICENSE"] = TestLicense.Token },
        });
        await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Equal(
            ["extract_files", "list_files", "read_file", "server_info"],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools.Where(t => t.Name != "extract_files"), t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.False(tools.Single(t => t.Name == "extract_files").ProtocolTool.Annotations?.ReadOnlyHint);

        server.Zip("a.zip", new Dictionary<string, object> { ["logs/app.log"] = "hello from the archive\n" });
        CallToolResult result = await client.CallToolAsync("read_file", new Dictionary<string, object?>
        {
            ["archive"] = "a.zip",
            ["path"] = "logs/app.log",
        }, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("hello from the archive", text, StringComparison.Ordinal);
    }
}
