// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Fbmcp.Admin.Tests;

/// <summary>save_workflow_config saves only after a yes: from the user through the client, or with the code of the shown changes.</summary>
public class SaveConfirmationTests
{
    private const string Stored = """{"workflowId":"w","eTag":"\"r7\"","config":{"id":"w","rules":{"entries":[{"name":"pay","within":"5m"}]}}}""";
    private const string Changed = """{"id":"w","rules":{"entries":[{"name":"pay","within":"10m"}]}}""";

    private static (OperatorClient, FakeHandler) Api() => Fake.Operator(r => (HttpStatusCode.OK,
        r.Method == HttpMethod.Put ? """{"revision":8,"eTag":"\"r8\"","warnings":[]}""" : Stored));

    private static int Puts(FakeHandler h) => h.Requests.Count(r => r.Method == HttpMethod.Put);

    [Fact]
    public async Task The_first_call_saves_nothing_and_shows_the_changes()
    {
        (OperatorClient api, FakeHandler h) = Api();
        var tools = new WorkflowTools(api);

        SavedOut first = await tools.SaveWorkflowConfig("w", JsonElement.Parse(Changed), "\"r7\"");

        Assert.False(first.Saved);
        Assert.Equal(["/rules/entries/0/within: \"5m\" → \"10m\""], first.Changes!);
        Assert.Equal(0, Puts(h));

        SavedOut second = await tools.SaveWorkflowConfig("w", JsonElement.Parse(Changed), "\"r7\"", first.Confirmation);

        Assert.True(second.Saved);
        Assert.Equal(1, Puts(h));
    }

    [Fact]
    public async Task A_code_does_not_save_another_config()
    {
        (OperatorClient api, FakeHandler h) = Api();
        var tools = new WorkflowTools(api);
        SavedOut first = await tools.SaveWorkflowConfig("w", JsonElement.Parse(Changed), "\"r7\"");

        SavedOut other = await tools.SaveWorkflowConfig("w",
            JsonElement.Parse(Changed.Replace("10m", "20m", StringComparison.Ordinal)), "\"r7\"", first.Confirmation);

        Assert.False(other.Saved);
        Assert.Equal(0, Puts(h));
    }

    [Fact]
    public async Task An_old_etag_or_an_unchanged_config_is_refused_before_asking()
    {
        (OperatorClient api, _) = Api();
        var tools = new WorkflowTools(api);

        McpException old = await Assert.ThrowsAsync<McpException>(() => tools.SaveWorkflowConfig("w", JsonElement.Parse(Changed), "\"r6\""));
        McpException same = await Assert.ThrowsAsync<McpException>(() => tools.SaveWorkflowConfig("w",
            JsonElement.Parse(Changed.Replace("10m", "5m", StringComparison.Ordinal)), "\"r7\""));

        Assert.Contains("newer revision", old.Message, StringComparison.Ordinal);
        Assert.Contains("nothing to save", same.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("accept", 1)]
    [InlineData("decline", 0)]
    [InlineData("cancel", 0)]
    public async Task A_client_that_can_ask_its_user_is_asked(string action, int puts)
    {
        (OperatorClient api, FakeHandler h) = Api();
        string? question = null;
        await using WebApplication app = await ServeAsync(api);
        await using McpClient client = await ConnectAsync(app, new McpClientOptions
        {
            Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new() } },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (p, _) =>
                {
                    question = p?.Message;
                    return ValueTask.FromResult(new ElicitResult { Action = action });
                },
            },
        });

        // A made-up code must not get around the question.
        CallToolResult result = await client.CallToolAsync("save_workflow_config", Args("made-up"));

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("10m", question, StringComparison.Ordinal);
        Assert.Equal(puts, Puts(h));
    }

    [Fact]
    public async Task A_client_that_cannot_ask_gets_the_changes_and_the_code()
    {
        (OperatorClient api, FakeHandler h) = Api();
        await using WebApplication app = await ServeAsync(api);
        await using McpClient client = await ConnectAsync(app, new McpClientOptions());

        CallToolResult result = await client.CallToolAsync("save_workflow_config", Args(null));

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("confirmation", string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text)), StringComparison.Ordinal);
        Assert.Equal(0, Puts(h));
    }

    private static Dictionary<string, object?> Args(string? confirmation) => new()
    {
        ["workflowId"] = "w",
        ["config"] = JsonElement.Parse(Changed),
        ["eTag"] = "\"r7\"",
        ["confirmation"] = confirmation,
    };

    /// <summary>The tools behind the same HTTP transport as Program.cs, without the sign-in.</summary>
    private static async Task<WebApplication> ServeAsync(OperatorClient api)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(api);
        builder.Services.AddMcpServer().WithHttpTransport().WithTools<WorkflowTools>();
        WebApplication app = builder.Build();
        app.MapMcp("/mcp");
        await app.StartAsync();
        return app;
    }

    private static Task<McpClient> ConnectAsync(WebApplication app, McpClientOptions options) => McpClient.CreateAsync(
        new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            app.GetTestClient(), ownsHttpClient: true),
        options);
}
