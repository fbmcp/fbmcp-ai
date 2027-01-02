// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Admin;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Tools;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-admin");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.AddServiceIdentity();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<AssistOptions>().Bind(builder.Configuration.GetSection(AssistOptions.Section));
builder.Services.AddOptions<GuestTextsOptions>().Bind(builder.Configuration.GetSection(GuestTextsOptions.Section));
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section));
builder.Services.AddOptions<McpOptions>().Bind(builder.Configuration.GetSection(McpOptions.Section));

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();
McpOptions mcp = builder.Configuration.GetSection(McpOptions.Section).Get<McpOptions>() ?? new();
GuestTextsOptions guests = builder.Configuration.GetSection(GuestTextsOptions.Section).Get<GuestTextsOptions>() ?? new();
AssistOptions assist = builder.Configuration.GetSection(AssistOptions.Section).Get<AssistOptions>() ?? new();

// fbmcp-a checks the caller's token, exchanges it for the services it configures, and knows the user's roles.
builder.Services.AddFbmcpAuth(builder.Configuration, o =>
{
    o.Audience = "fbmcp-admin";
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
builder.Services.AddHttpClient<AssistClient>(AssistClient.HttpClientName, (sp, http) =>
    {
        AssistOptions o = sp.GetRequiredService<IOptions<AssistOptions>>().Value;
        http.BaseAddress = o.BaseUrl;
        http.Timeout = o.Timeout;
    })
    .ToService(ServiceNames.Assist)
    .AddFbmcpAuthTokenHandler(assist.Audience);
builder.Services.AddHttpClient<ReviewAiClient>(http =>
    {
        http.BaseAddress = guests.ReviewsUrl;
        http.Timeout = guests.Timeout;
    })
    .ToService(ServiceNames.Houses)
    .AddFbmcpAuthTokenHandler(guests.Audience);
builder.Services.AddHttpClient<MessageAiClient>(http =>
    {
        http.BaseAddress = guests.MessagesUrl;
        http.Timeout = guests.Timeout;
    })
    .ToService(ServiceNames.Messages)
    .AddFbmcpAuthTokenHandler(guests.Audience);

// Incoming tokens: issued by the fbmcp realm for this server (audience fbmcp-admin). Unauthenticated callers get a 401
// with the protected resource metadata (RFC 9728), which tells MCP clients to sign in at Keycloak.
builder.Services.AddAuthentication().AddMcp(options =>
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
// Only admins configure the portal. The services check each change again; this stops everyone else's token
// at the door.

builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "fbmcp-admin", Title = "fbmcp admin", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "4.1.0" };
        options.ServerInstructions =
            "Configures the fbmcp portal (daph) as the signed-in user: workflow configs and their business rules, " +
            "the Overview's attention thresholds per workflow, agents and their credentials, licenses, and daph's AI " +
            "mode (on or off, and its model), and the models that read what guests of the houses write. Only admins can use this server, and the services check the user again for every change. Read " +
            "before you write: get_workflow before save_workflow_config (pass its eTag), get_ai_mode before " +
            "set_ai_model, get_guest_ai before set_guest_ai_model and switch_guest_ai. Call workflow_help before writing a config or a rule. Try a changed config on sample lines with " +
            "test_workflow_config before saving it. save_workflow_config never saves at the first call: the user is asked, " +
            "or it answers with the changes to show them. Tell the user what will change and get a yes before " +
            "disable_agent, revoke_credential, switch_ai_off, set_guest_ai_model, switch_guest_ai, delete_guest_ai_model and set_attention_thresholds.";
    })
    .WithHttpTransport()
    .WithTools<WorkflowTools>()
    .WithTools<HelpTools>()
    .WithTools<AgentTools>()
    .WithTools<LicenseTools>()
    .WithTools<AiModeTools>()
    .WithTools<GuestAiTools>()
    .WithTools<SystemTools>()
    .WithTools<MonitoringAdminTools>();

WebApplication app = builder.Build();

app.UseServiceCallers(new ServiceCallers()
    .AllowLocal("/health")
    .Allow("/", ServiceNames.Proxy));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapMcp(mcp.PublicUrl.AbsolutePath).RequireAuthorization(Permissions.AdministrationUse);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
