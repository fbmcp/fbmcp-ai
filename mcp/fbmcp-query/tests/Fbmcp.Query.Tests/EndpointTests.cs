// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Tests;
using Fbmcp.Query.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace Fbmcp.Query.Tests;

/// <summary>The MCP endpoint refuses anonymous callers and tells MCP clients where to sign in (RFC 9728).</summary>
public sealed class EndpointTests : IClassFixture<EndpointTests.Factory>
{
    private readonly Factory _factory;

    public EndpointTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Keycloak:Authority", "http://kc.test/realms/fbmcp");
            builder.UseSetting("Auth:ServiceUrl", "http://fbmcp-a.test");
            builder.ConfigureServices(s => s.AddTestCaller(ServiceNames.Proxy));
            builder.UseSetting("Auth:Audience", "fbmcp-mcp");
            builder.UseSetting("Mcp:PublicUrl", "http://localhost:5090/mcp");
        }
    }

    [Fact]
    public async Task Anonymous_mcp_calls_get_401_with_resource_metadata()
    {
        using HttpClient http = _factory.CreateClient();
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate.Select(h => h.ToString()));
        Assert.Contains("resource_metadata=", challenge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resource_metadata_names_keycloak_as_the_authorization_server()
    {
        using HttpClient http = _factory.CreateClient();

        string json = await http.GetStringAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative));

        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("http://localhost:5090/mcp", doc.RootElement.GetProperty("resource").GetString());
        Assert.Equal("http://kc.test/realms/fbmcp", doc.RootElement.GetProperty("authorization_servers")[0].GetString());
    }

    [Fact]
    public async Task A_domain_endpoint_asks_for_sign_in_like_the_main_one()
    {
        using HttpClient http = _factory.CreateClient();
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await http.PostAsync(new Uri("/mcp/hotels", UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate.Select(h => h.ToString()));
        Assert.Contains("resource_metadata=", challenge, StringComparison.Ordinal);
        string metadata = challenge[(challenge.IndexOf("resource_metadata=\"", StringComparison.Ordinal) + 19)..].Split('"')[0];
        string json = await http.GetStringAsync(new Uri(new Uri(metadata).PathAndQuery, UriKind.Relative));
        Assert.Equal("http://localhost:5090/mcp/hotels", JsonElement.Parse(json).GetProperty("resource").GetString());
    }

    [Theory]
    [InlineData("/mcp/general")]
    [InlineData("/mcp/Hotels")]
    [InlineData("/mcp/crypto")]
    public async Task An_unknown_domain_is_not_found(string path)
    {
        using HttpClient http = _factory.CreateClient();
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await http.PostAsync(new Uri(path, UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/mcp/real-estate", false)]
    [InlineData("/mcp/financial", false)]
    [InlineData("/mcp/monitoring", true)]
    [InlineData("/mcp", true)]
    public async Task Only_monitoring_has_the_alert_and_trace_tools(string path, bool monitoring)
    {
        // The order of the calls must not matter: a session may not change the tools of another.
        using WebApplicationFactory<Program> host = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<AuthApiClient, AnyUser>()));
        await ToolNames(host, "/mcp/real-estate");
        string[] tools = await ToolNames(host, path);

        Assert.All(MonitoringTools.MonitoringOnly, name => Assert.Equal(monitoring, tools.Contains(name)));
        Assert.Contains("list_workflows", tools);
        Assert.Contains("export_report_markdown", tools);
    }

    private static async Task<string[]> ToolNames(WebApplicationFactory<Program> host, string path)
    {
        using HttpClient http = host.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", "a-token");
        await using var transport = new HttpClientTransport(new() { Endpoint = new Uri(http.BaseAddress!, path), TransportMode = HttpTransportMode.StreamableHttp }, http);
        await using McpClient client = await McpClient.CreateAsync(transport);
        return [.. (await client.ListToolsAsync()).Select(t => t.Name)];
    }

    /// <summary>fbmcp-a for these tests: every token is a viewer's.</summary>
    private sealed class AnyUser(IMemoryCache cache, IOptions<AuthOptions> options) : AuthApiClient(new HttpClient(), cache, options)
    {
        public override Task<AuthUser?> IntrospectAsync(string token, CancellationToken ct) =>
            Task.FromResult<AuthUser?>(new AuthUser("u1", "ann", ["viewer"]));
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("viewer", true)]
    [InlineData("operator", true)]
    [InlineData("admin", true)]
    public async Task Someone_without_a_role_does_not_get_in(string role, bool allowed)
    {
        using WebApplicationFactory<Program> host = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<AuthApiClient, RoleIsToken>()));
        using HttpClient http = host.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", role);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        foreach (string path in new[] { "/mcp", "/mcp/hotels" })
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
        using HttpClient http = _factory.CreateClient();
        http.DefaultRequestHeaders.Add(TestCaller.Header, TestCaller.Local);
        using HttpResponseMessage response = await http.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
