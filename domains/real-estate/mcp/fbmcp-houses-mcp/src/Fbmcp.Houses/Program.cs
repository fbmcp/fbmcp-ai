// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Fbmcp.Houses;
using Fbmcp.Houses.Api;
using Fbmcp.Houses.Tools;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-houses-mcp");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.AddServiceIdentity();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<CrudOptions>().Bind(builder.Configuration.GetSection(CrudOptions.Section));
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section));
builder.Services.AddOptions<McpOptions>().Bind(builder.Configuration.GetSection(McpOptions.Section));

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();
McpOptions mcp = builder.Configuration.GetSection(McpOptions.Section).Get<McpOptions>() ?? new();
CrudOptions crud = builder.Configuration.GetSection(CrudOptions.Section).Get<CrudOptions>() ?? new();

// fbmcp-a checks the caller's token and exchanges it for fbmcp-crud; every call to fbmcp-crud carries that token,
// so fbmcp-crud shows the caller's own houses only.
builder.Services.AddFbmcpAuth(builder.Configuration, o =>
{
    o.Audience = keycloak.ClientId;
    o.ChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
});
builder.Services.AddHttpClient<CrudClient>(CrudClient.HttpClientName, (sp, http) =>
    {
        CrudOptions o = sp.GetRequiredService<IOptions<CrudOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .ToService(ServiceNames.Houses)
    .AddFbmcpAuthTokenHandler(crud.Audience);

// Unauthenticated callers get a 401 with the protected resource metadata (RFC 9728), which tells MCP clients to sign
// in at Keycloak, as for fbmcp-query.
builder.Services.AddAuthentication().AddMcp(options =>
    {
        options.ResourceMetadata = new ProtectedResourceMetadata
        {
            Resource = mcp.PublicUrl.AbsoluteUri,
            AuthorizationServers = { keycloak.Authority },
            ScopesSupported = ["openid"],
            ResourceName = "fbmcp houses",
        };
    });

builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "fbmcp-houses-mcp", Title = "fbmcp houses", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "4.1.0" };
        options.ServerInstructions =
            "Reads the signed-in user's own houses in fbmcp-crud: the houses, their bookings, maintenance tasks and ledger, " +
            "and fbmcp-crud's summaries of them. Read-only. Start with list_houses to get house ids. For what needs the user use needs_me. For totals use " +
            "portfolio_summary or house_summary and quote their numbers. For the market around a house, use the real-estate " +
            "data server (fbmcp-query's real-estate endpoint).";
    })
    .WithHttpTransport()
    .WithTools<HouseTools>();

WebApplication app = builder.Build();

// Programs of users come through the proxy, and the assistant asks for them too.
app.UseServiceCallers(new ServiceCallers()
    .AllowLocal("/health")
    .Allow("/", ServiceNames.Proxy, ServiceNames.Assist));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapMcp(mcp.PublicUrl.AbsolutePath).RequireAuthorization(Permissions.RecordsUse);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
