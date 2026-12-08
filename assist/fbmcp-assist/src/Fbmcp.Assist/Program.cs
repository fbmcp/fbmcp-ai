// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Assist;
using Fbmcp.Assist.Auth;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Llm;
using Fbmcp.Assist.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-assist");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<QueryOptions>().Bind(builder.Configuration.GetSection(QueryOptions.Section));
builder.Services.AddOptions<LlmOptions>().Bind(builder.Configuration.GetSection(LlmOptions.Section))
    .Validate(o => o.MaxToolRounds is >= 1 and <= 20, "Llm:MaxToolRounds is 1-20.")
    .ValidateOnStart();
builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.Section))
    .Validate(o => o.ClientSecret.Length > 0, "Keycloak:ClientSecret is required (the fbmcp-assist client's secret).")
    .ValidateOnStart();

KeycloakOptions keycloak = builder.Configuration.GetSection(KeycloakOptions.Section).Get<KeycloakOptions>() ?? new();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<ITokenSource, TokenExchanger>(TokenExchanger.HttpClientName);
builder.Services.AddHttpClient<TileChecker>(TileChecker.HttpClientName, (sp, http) =>
{
    FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
    http.BaseAddress = o.BaseUrl;
    http.Timeout = o.Timeout;
});
builder.Services.AddHttpClient(McpQueryTools.HttpClientName);
builder.Services.AddSingleton<IQueryTools, McpQueryTools>();
builder.Services.AddHttpClient(ModelSettings.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<ModelSettings>();
builder.Services.AddSingleton<IChatClient, CurrentModel>();

// Incoming tokens: daph's, issued by the fbmcp realm with this service as audience.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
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
});
builder.Services.AddAuthorization(o => o.AddPolicy(Admin.Policy, p => p.RequireAssertion(ctx => Admin.Is(ctx.User, keycloak))));
Cors.Add(builder.Services, builder.Configuration);
ChatRateLimit.Add(builder.Services, builder.Configuration);

WebApplication app = builder.Build();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
ChatEndpoints.Map(app);
SettingsEndpoints.Map(app);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;

/// <summary>daph's origins, when it is not served from the same origin (<c>Cors:Origins</c>).</summary>
internal static class Cors
{
    public const string Portal = "portal";

    public static void Add(IServiceCollection services, IConfiguration config) =>
        services.AddCors(o => o.AddPolicy(Portal, p => p
            .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? [])
            .WithHeaders("Authorization", "Content-Type")
            .WithMethods("GET", "POST", "PUT", "DELETE")));
}
