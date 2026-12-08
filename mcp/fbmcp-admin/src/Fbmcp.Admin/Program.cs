// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Admin;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Auth;
using Fbmcp.Admin.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-admin");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<AssistOptions>().Bind(builder.Configuration.GetSection(AssistOptions.Section));
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section))
    .Validate(o => o.ClientSecret.Length > 0, "Keycloak:ClientSecret is required (the fbmcp-admin client's secret).")
    .ValidateOnStart();
builder.Services.AddOptions<McpOptions>().Bind(builder.Configuration.GetSection(McpOptions.Section));

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();
McpOptions mcp = builder.Configuration.GetSection(McpOptions.Section).Get<McpOptions>() ?? new();

builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();

// Keycloak: token exchange only. fbmcp-c and fbmcp-assist: every call carries the caller's exchanged token.
builder.Services.AddHttpClient<TokenExchanger>(TokenExchanger.HttpClientName);
builder.Services.AddTransient<ExchangedTokenHandler>();
builder.Services.AddHttpClient<OperatorClient>(OperatorClient.HttpClientName, (sp, http) =>
    {
        FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .AddHttpMessageHandler<ExchangedTokenHandler>();
builder.Services.AddHttpClient<AssistClient>(AssistClient.HttpClientName, (sp, http) =>
    {
        AssistOptions o = sp.GetRequiredService<IOptions<AssistOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .AddHttpMessageHandler<ExchangedTokenHandler>();

// Incoming tokens: issued by the fbmcp realm for this server (audience fbmcp-admin). Unauthenticated callers get a 401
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
            // fbmcp-admin is an optional scope of the MCP client: only a client that asks for it gets a token for
            // this server, with the user's fbmcp-c roles in it.
            ScopesSupported = ["openid", "fbmcp-admin"],
            ResourceName = "fbmcp admin",
        };
    });
// Only operators and admins configure the portal. fbmcp-c and fbmcp-assist check each change again; this stops a
// viewer's token at the door (Keycloak puts fbmcp-c's client roles in resource_access.fbmcp-c.roles).
builder.Services.AddAuthorization(options =>
    options.AddPolicy(AdminRoles.Policy, policy => policy.RequireAssertion(ctx => AdminRoles.Allowed(ctx.User))));

builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "fbmcp-admin", Title = "fbmcp admin", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "4.0.0" };
        options.ServerInstructions =
            "Configures the fbmcp portal (daph) as the signed-in user: workflow configs and their business rules, " +
            "the Overview's attention thresholds per workflow, agents and their credentials, licenses, and daph's AI " +
            "mode (on or off, and its model). fbmcp-c and fbmcp-assist check the user's roles for every change. Read " +
            "before you write: get_workflow before save_workflow_config (pass its eTag), get_ai_mode before " +
            "set_ai_model. Try a changed config on sample lines with test_workflow_config before saving it. Tell the " +
            "user what will change and get a yes before disable_agent, revoke_credential, switch_ai_off, " +
            "set_attention_thresholds and saving a config.";
    })
    .WithHttpTransport()
    .WithTools<WorkflowTools>()
    .WithTools<AgentTools>()
    .WithTools<LicenseTools>()
    .WithTools<AiModeTools>()
    .WithTools<SystemTools>();

WebApplication app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapMcp(mcp.PublicUrl.AbsolutePath).RequireAuthorization(AdminRoles.Policy);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
