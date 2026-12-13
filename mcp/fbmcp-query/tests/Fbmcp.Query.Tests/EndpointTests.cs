// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
            builder.UseSetting("Auth:ServiceSecret", "test-secret");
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
        Assert.Equal("http://localhost:5090/mcp/hotels", JsonDocument.Parse(json).RootElement.GetProperty("resource").GetString());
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

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        using HttpClient http = _factory.CreateClient();
        using HttpResponseMessage response = await http.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
