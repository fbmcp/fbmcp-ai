// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Query;
using Fbmcp.Query.Api;
using Fbmcp.Query.Auth;
using Fbmcp.Query.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-query");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section))
    .Validate(o => o.ClientSecret.Length > 0, "Keycloak:ClientSecret is required (the fbmcp-mcp client's secret).")
    .ValidateOnStart();
builder.Services.AddOptions<McpOptions>().Bind(builder.Configuration.GetSection(McpOptions.Section));

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();
McpOptions mcp = builder.Configuration.GetSection(McpOptions.Section).Get<McpOptions>() ?? new();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<PortalLinks>();

// Keycloak: token exchange only. fbmcp-c: every call carries the caller's exchanged token.
builder.Services.AddHttpClient<TokenExchanger>(TokenExchanger.HttpClientName);
builder.Services.AddTransient<ExchangedTokenHandler>();
builder.Services.AddHttpClient<OperatorClient>(OperatorClient.HttpClientName, (sp, http) =>
    {
        FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .AddHttpMessageHandler<ExchangedTokenHandler>();

// Incoming tokens: issued by the fbmcp realm for this server (audience fbmcp-mcp). Unauthenticated callers get a 401
// with the protected resource metadata (RFC 9728), which tells MCP clients to sign in at Keycloak.
builder.Services.AddAuthentication(options =>
    {
        options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.Authority = keycloak.Authority;
        if (!string.IsNullOrEmpty(keycloak.MetadataAddress))
        {
            options.MetadataAddress = keycloak.MetadataAddress;
        }
        options.RequireHttpsMetadata = keycloak.RequireHttpsMetadata;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidIssuer = keycloak.Authority;
        options.TokenValidationParameters.ValidAudience = keycloak.ClientId;
        options.TokenValidationParameters.NameClaimType = "preferred_username";
    })
    .AddMcp(options =>
    {
        options.ResourceMetadata = new ProtectedResourceMetadata
        {
            Resource = mcp.PublicUrl.AbsoluteUri,
            AuthorizationServers = { keycloak.Authority },
            ScopesSupported = ["openid"],
            ResourceName = "fbmcp query",
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "fbmcp-query", Title = "fbmcp query", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "4.0.0" };
        options.ServerInstructions =
            "Answers analytical questions across arbitrary workflows (event logs, financial series, school data, real-estate records, timed or dateless) " +
            "from fbmcp-c's data. For 'is anything wrong' or 'what needs attention', start with workflow_overview. Otherwise start with " +
            "list_workflows to map the user's words to a workflow id; several ids separated by commas query a set of workflows. Prefer " +
            "count_matches, top_categories, category_trend, measure_stats and query_analytics over raw row tools. Use query_analytics for arbitrary sums, quantiles, time buckets, filters and 0-2D groupings. Time ranges are UTC; " +
            "'last week' means last_7d. Every answer repeats the resolved range or states when all rows were queried.";
    })
    .WithHttpTransport()
    .WithTools<SummaryTools>()
    .WithTools<QueryAnalyticsTools>()
    .WithTools<RowTools>()
    .WithTools<SystemTools>()
    .WithTools<RuleTools>()
    .WithTools<OverviewTools>()
    .WithTools<ReportTools>();

WebApplication app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapMcp(mcp.PublicUrl.AbsolutePath).RequireAuthorization();

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
