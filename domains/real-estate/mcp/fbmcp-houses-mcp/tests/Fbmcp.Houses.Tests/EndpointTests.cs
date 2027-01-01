// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Fbmcp.Houses.Tests;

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
            builder.UseSetting("Auth:Audience", "fbmcp-mcp");
            builder.UseSetting("Mcp:PublicUrl", "http://localhost:5140/mcp");
        }
    }

    [Fact]
    public async Task Anonymous_calls_get_401_and_the_metadata_names_keycloak()
    {
        using HttpClient http = factory.CreateClient();
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("resource_metadata=", string.Join(" ", response.Headers.WwwAuthenticate.Select(h => h.ToString())), StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative)));
        Assert.Equal("http://localhost:5140/mcp", doc.RootElement.GetProperty("resource").GetString());
        Assert.Equal("http://kc.test/realms/fbmcp", doc.RootElement.GetProperty("authorization_servers")[0].GetString());
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("viewer", true)]
    [InlineData("operator", true)]
    [InlineData("admin", true)]
    public async Task Someone_without_a_role_does_not_get_in(string role, bool allowed)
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
}
