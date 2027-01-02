// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Tests;
using Fbmcp.Admin.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Microsoft.Extensions.Caching.Memory;

namespace Fbmcp.Admin.Tests;

/// <summary>The MCP endpoint refuses anonymous callers and tells MCP clients where to sign in (RFC 9728).</summary>
public sealed class EndpointTests(EndpointTests.Factory factory) : IClassFixture<EndpointTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Keycloak:Authority", "http://kc.test/realms/fbmcp");
            builder.UseSetting("Auth:ServiceUrl", "http://fbmcp-a.test");
            builder.ConfigureServices(s => s.AddTestCaller(ServiceNames.Proxy));
            builder.UseSetting("Auth:Audience", "fbmcp-admin");
            builder.UseSetting("Mcp:PublicUrl", "http://localhost:5110/mcp");
        }
    }

    [Fact]
    public async Task Anonymous_mcp_calls_get_401_with_resource_metadata()
    {
        using HttpClient http = factory.CreateClient();
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate.Select(h => h.ToString()));
        Assert.Contains("resource_metadata=", challenge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resource_metadata_names_keycloak_as_the_authorization_server()
    {
        using HttpClient http = factory.CreateClient();

        string json = await http.GetStringAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative));

        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("http://localhost:5110/mcp", doc.RootElement.GetProperty("resource").GetString());
        Assert.Equal("http://kc.test/realms/fbmcp", doc.RootElement.GetProperty("authorization_servers")[0].GetString());
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("viewer", false)]
    [InlineData("operator", false)]
    [InlineData("admin", true)]
    public async Task Only_an_admin_gets_in(string role, bool allowed)
    {
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<AuthApiClient, RoleIsToken>()));
        using HttpClient http = host.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", role);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        foreach (string path in new[] { "/mcp" })
        {
            using var body = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(new Uri(path, UriKind.Relative), body);
            Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    /// <summary>fbmcp-a for this test: the token is the name of the user's only role.</summary>
    private sealed class RoleIsToken(IMemoryCache cache, IOptions<AuthOptions> options) : AuthApiClient(new HttpClient(), cache, options)
    {
        public override Task<AuthUser?> IntrospectAsync(string token, CancellationToken ct) =>
            Task.FromResult<AuthUser?>(new AuthUser("u1", "ann", token == "none" ? [] : [token]));
    }

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        using HttpClient http = factory.CreateClient();
        http.DefaultRequestHeaders.Add(TestCaller.Header, TestCaller.Local);
        using HttpResponseMessage response = await http.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task An_installation_without_houses_says_so()
    {
        // The deployment passes empty addresses then.
        using WebApplicationFactory<Program> without = factory.WithWebHostBuilder(b => b
            .UseSetting("GuestTexts:ReviewsUrl", "").UseSetting("GuestTexts:MessagesUrl", ""));
        using IServiceScope scope = without.Services.CreateScope();
        GuestAiTools tools = ActivatorUtilities.CreateInstance<GuestAiTools>(scope.ServiceProvider);
        foreach (string texts in new[] { "reviews", "messages" })
        {
            McpException e = await Assert.ThrowsAsync<McpException>(() => tools.GetGuestAi(texts));
            Assert.Contains("is not configured", e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_tool_is_registered_with_its_annotations()
    {
        McpServerOptions o = factory.Services.GetRequiredService<IOptions<McpServerOptions>>().Value;
        Dictionary<string, McpServerTool> tools = o.ToolCollection!.ToDictionary(t => t.ProtocolTool.Name);

        Assert.Equal(
            ["acknowledge_alert", "create_change_event", "create_silence", "delete_guest_ai_model", "delete_silence", "delete_workflow", "deliver_report",
             "diff_revisions", "disable_agent", "enable_agent", "get_agent", "get_ai_mode", "get_guest_ai", "get_revision", "get_workflow",
             "issue_credential", "list_agents", "list_ai_models", "list_credentials", "list_guest_ai_models", "list_licenses", "list_revisions", "list_rules",
             "list_workflows", "preview_rule", "register_agent", "reset_workflow_cursor", "resolve_alert", "revoke_credential", "sandbox_status", "save_workflow_config", "set_agent_workflows", "set_ai_model",
             "set_attention_thresholds", "set_guest_ai_model", "switch_ai_off", "switch_guest_ai", "test_ai_model", "test_guest_ai_model", "test_workflow_config", "upload_license", "whoami", "workflow_help"],
            tools.Keys.Order(StringComparer.Ordinal));
        foreach (string destructive in new[] { "delete_guest_ai_model", "set_guest_ai_model", "switch_guest_ai", "delete_silence", "delete_workflow", "disable_agent", "reset_workflow_cursor", "revoke_credential", "switch_ai_off" })
        {
            Assert.True(tools[destructive].ProtocolTool.Annotations!.DestructiveHint);
        }
        Assert.Contains("\"config\"", tools["save_workflow_config"].ProtocolTool.InputSchema.GetRawText(), StringComparison.Ordinal);
        // The request context is filled in by the server, not by the model.
        Assert.DoesNotContain("\"context\"", tools["save_workflow_config"].ProtocolTool.InputSchema.GetRawText(), StringComparison.Ordinal);
        Assert.True(tools["test_workflow_config"].ProtocolTool.Annotations!.ReadOnlyHint);
        Assert.False(tools["set_attention_thresholds"].ProtocolTool.Annotations!.ReadOnlyHint);
    }
}
