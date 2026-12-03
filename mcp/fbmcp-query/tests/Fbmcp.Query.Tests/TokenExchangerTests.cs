// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Fbmcp.Query.Tests;

public class TokenExchangerTests
{
    private static (TokenExchanger, FakeHandler) Create(HttpStatusCode status, string body)
    {
        var handler = new FakeHandler(_ => (status, body));
        var options = Options.Create(new KeycloakOptions
        {
            Authority = "http://kc/realms/fbmcp",
            ClientId = "fbmcp-mcp",
            ClientSecret = "s3cret",
            TargetAudience = "fbmcp-c",
        });
        var cache = new MemoryCache(new MemoryCacheOptions());
        return (new TokenExchanger(new HttpClient(handler), options, cache), handler);
    }

    [Fact]
    public async Task Exchanges_for_the_fbmcp_c_audience_as_this_client()
    {
        (TokenExchanger tx, FakeHandler h) = Create(HttpStatusCode.OK, """{"access_token":"for-fbmcp-c","expires_in":300}""");

        string token = await tx.ExchangeAsync("user-token", CancellationToken.None);

        Assert.Equal("for-fbmcp-c", token);
        HttpRequestMessage req = Assert.Single(h.Requests);
        Assert.Equal("http://kc/realms/fbmcp/protocol/openid-connect/token", req.RequestUri!.ToString());
        string form = h.Bodies[0];
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange", form, StringComparison.Ordinal);
        Assert.Contains("client_id=fbmcp-mcp", form, StringComparison.Ordinal);
        Assert.Contains("client_secret=s3cret", form, StringComparison.Ordinal);
        Assert.Contains("subject_token=user-token", form, StringComparison.Ordinal);
        Assert.Contains("audience=fbmcp-c", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Caches_the_exchanged_token_per_caller_token()
    {
        (TokenExchanger tx, FakeHandler h) = Create(HttpStatusCode.OK, """{"access_token":"x","expires_in":300}""");

        await tx.ExchangeAsync("user-a", CancellationToken.None);
        await tx.ExchangeAsync("user-a", CancellationToken.None);
        await tx.ExchangeAsync("user-b", CancellationToken.None);

        Assert.Equal(2, h.Requests.Count);
    }

    [Fact]
    public async Task Does_not_cache_a_token_about_to_expire()
    {
        (TokenExchanger tx, FakeHandler h) = Create(HttpStatusCode.OK, """{"access_token":"x","expires_in":10}""");

        await tx.ExchangeAsync("user-a", CancellationToken.None);
        await tx.ExchangeAsync("user-a", CancellationToken.None);

        Assert.Equal(2, h.Requests.Count);
    }

    [Fact]
    public async Task A_refusal_names_keycloaks_reason_but_not_the_token()
    {
        (TokenExchanger tx, _) = Create(HttpStatusCode.BadRequest,
            """{"error":"invalid_request","error_description":"Client is not within the token audience"}""");

        TokenExchangeException e = await Assert.ThrowsAsync<TokenExchangeException>(() => tx.ExchangeAsync("user-token", CancellationToken.None));

        Assert.Contains("Client is not within the token audience", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("user-token", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bearer abc", "abc")]
    [InlineData("bearer abc ", "abc")]
    [InlineData("Basic abc", null)]
    [InlineData("Bearer ", null)]
    [InlineData(null, null)]
    public void Reads_the_bearer_token_of_the_mcp_request(string? header, string? expected)
    {
        var ctx = new DefaultHttpContext();
        if (header is not null)
        {
            ctx.Request.Headers.Authorization = header;
        }
        Assert.Equal(expected, ExchangedTokenHandler.BearerToken(ctx));
    }
}
