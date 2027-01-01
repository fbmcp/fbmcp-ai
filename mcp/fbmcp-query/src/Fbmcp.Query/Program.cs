// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Query;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Server;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-query");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.AddServiceIdentity();
builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section));
builder.Services.AddOptions<McpOptions>().Bind(builder.Configuration.GetSection(McpOptions.Section));

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();
McpOptions mcp = builder.Configuration.GetSection(McpOptions.Section).Get<McpOptions>() ?? new();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddTransient<PortalLinks>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<DomainScope>();
builder.Services.Configure<RouteOptions>(o => o.SetParameterPolicy<DomainRouteConstraint>(DomainRouteConstraint.Name));

// fbmcp-a checks the caller's token and exchanges it for fbmcp-c; every call to fbmcp-c carries that token.
builder.Services.AddFbmcpAuth(builder.Configuration, o =>
{
    o.Audience = keycloak.ClientId;
    o.ChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
});
builder.Services.AddHttpClient<OperatorClient>(OperatorClient.HttpClientName, (sp, http) =>
    {
        FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .ToService(ServiceNames.Core)
    .AddFbmcpAuthTokenHandler("fbmcp-c");

// Incoming tokens: issued by the fbmcp realm for this server (audience fbmcp-mcp), checked by fbmcp-a. Unauthenticated
// callers get a 401 with the protected resource metadata (RFC 9728), which tells MCP clients to sign in at Keycloak.
builder.Services.AddAuthentication().AddMcp(options =>
    {
        options.ResourceMetadata = new ProtectedResourceMetadata
        {
            Resource = mcp.PublicUrl.AbsoluteUri,
            AuthorizationServers = { keycloak.Authority },
            ScopesSupported = ["openid"],
            ResourceName = "fbmcp query",
        };
        // /mcp/{domain} is its own resource (RFC 9728): its metadata, at /.well-known/oauth-protected-resource/mcp/{domain}, names it.
        options.Events.OnResourceMetadataRequest = ctx =>
        {
            string prefix = "/.well-known/oauth-protected-resource" + mcp.PublicUrl.AbsolutePath.TrimEnd('/') + "/";
            string path = ctx.HttpContext.Request.Path.Value ?? "";
            string? domain = path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : null;
            ctx.ResourceMetadata = new ProtectedResourceMetadata
            {
                Resource = DomainScope.IsKnown(domain) ? mcp.PublicUrl.AbsoluteUri.TrimEnd('/') + "/" + domain : mcp.PublicUrl.AbsoluteUri,
                AuthorizationServers = { keycloak.Authority },
                ScopesSupported = ["openid"],
                ResourceName = DomainScope.IsKnown(domain) ? $"fbmcp query ({domain})" : "fbmcp query",
            };
            return Task.CompletedTask;
        };
    });

builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "fbmcp-query", Title = "fbmcp query", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "4.1.0" };
        options.ServerInstructions =
            "Answers analytical questions across arbitrary workflows (event logs, financial series, school data, real-estate records, timed or dateless) " +
            "from fbmcp-c's data. For 'is anything wrong' or 'what needs attention', start with workflow_overview. Otherwise start with " +
            "list_workflows to map the user's words to a workflow id; several ids separated by commas query a set of workflows. Prefer " +
            "count_matches, top_categories, category_trend, measure_stats and query_analytics over raw row tools. Use query_analytics for arbitrary sums, quantiles, time buckets, filters and 0-2D groupings. Time ranges are UTC; " +
            "'last week' means last_7d. Every answer repeats the resolved range or states when all rows were queried.";
    })
    .WithHttpTransport(t => t.ConfigureSessionOptions = (http, options, _) =>
    {
        // /mcp/{domain}: say so in the instructions, so the model does not look for other domains' workflows.
        if (http.GetRouteValue(DomainScope.RouteKey) is string domain)
        {
            options.ServerInstructions += $" This endpoint serves the {domain} domain only: list_workflows lists its workflows, " +
                "a workflow of another domain is not found, and 'every workflow' means every workflow of this domain.";
            // Alerts, traces and the service map are about monitored systems: other domains do not have them.
            if (domain != DomainScope.Monitoring && options.ToolCollection is { } tools)
            {
                foreach (string name in MonitoringTools.MonitoringOnly)
                {
                    if (tools.TryGetPrimitive(name, out McpServerTool? tool)) tools.Remove(tool);
                }
            }
        }
        return Task.CompletedTask;
    })
    .WithTools<SummaryTools>()
    .WithTools<QueryAnalyticsTools>()
    .WithTools<RowTools>()
    .WithTools<SystemTools>()
    .WithTools<RuleTools>()
    .WithTools<OverviewTools>()
    .WithTools<ReportTools>()
    .WithTools<MonitoringTools>();

WebApplication app = builder.Build();

// Programs of users come through the proxy, and the assistant asks for them too.
app.UseServiceCallers(new ServiceCallers()
    .AllowLocal("/health")
    .Allow("/", ServiceNames.Proxy, ServiceNames.Assist));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
string mcpPath = mcp.PublicUrl.AbsolutePath.TrimEnd('/');
app.MapMcp(mcpPath).RequireAuthorization(Permissions.DataRead);

// One domain's workflows only. The route takes only known domains, so any other path is 404.
app.MapMcp(mcpPath + "/{" + DomainScope.RouteKey + ":" + DomainRouteConstraint.Name + "}").RequireAuthorization(Permissions.DataRead);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
