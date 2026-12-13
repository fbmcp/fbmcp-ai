// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
            builder.UseSetting("Auth:ServiceSecret", "test-secret");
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

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        using HttpClient http = factory.CreateClient();
        using HttpResponseMessage response = await http.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
