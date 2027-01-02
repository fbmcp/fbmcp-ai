// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Assist;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Llm;
using Fbmcp.Assist.Tools;
using Fbmcp.Auth;
using Fbmcp.Auth.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("fbmcp-assist");

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.AddServiceIdentity();
builder.Services.AddOptions<FbmcpCOptions>().Bind(builder.Configuration.GetSection(FbmcpCOptions.Section));
builder.Services.AddOptions<QueryOptions>().Bind(builder.Configuration.GetSection(QueryOptions.Section));
builder.Services.AddOptions<LlmOptions>().Bind(builder.Configuration.GetSection(LlmOptions.Section))
    .Validate(o => o.MaxToolRounds is >= 1 and <= 20, "Llm:MaxToolRounds is 1-20.")
    .Validate(o => o.TokensPerAnswer is >= 1_000 and <= 10_000_000, "Llm:TokensPerAnswer is 1000-10000000.")
    .Validate(o => o.DailyTokensPerUser >= 0, "Llm:DailyTokensPerUser is 0 or more.")
    .Validate(o => ModelProfiles.IsKnown(o.Profile), "Llm:Profile is small, medium, large or empty.")
    .Validate(o => ExtraFields.Read(o.Options, out _) is not null, "Llm:Options is a JSON object without the fields that the assistant sets itself, such as {\"temperature\":0}.")
    .ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);

// fbmcp-a checks daph's token and exchanges it for fbmcp-query and fbmcp-c; the model's admin policy comes from it.
builder.Services.AddFbmcpAuth(builder.Configuration, o => o.Audience = "fbmcp-assist");
builder.Services.AddHttpClient<TileChecker>(TileChecker.HttpClientName, (sp, http) =>
{
    FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
    http.BaseAddress = o.BaseUrl;
    http.Timeout = o.Timeout;
}).ToService(ServiceNames.Core);
builder.Services.AddHttpClient(McpQueryTools.HttpClientName).ToService(ServiceNames.Query);
builder.Services.AddHttpClient(McpQueryTools.HousesClientName).ToService(ServiceNames.HousesMcp);
builder.Services.AddSingleton<IQueryTools, McpQueryTools>();
builder.Services.AddHttpClient(ModelSettings.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(sp => OutsideServers.Handler(sp.GetRequiredService<IOptions<LlmOptions>>().Value.BaseUrl is { } url ? [url] : []));
builder.Services.AddSingleton<ISavedModel, SavedModel>();
builder.Services.AddSingleton<ModelSettings>();
builder.Services.AddHostedService<ModelLoader>();
builder.Services.AddSingleton<IChatClient, CurrentModel>();
builder.Services.AddHttpClient(PromptStore.HttpClientName, (sp, http) =>
{
    FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
    http.BaseAddress = o.BaseUrl;
    http.Timeout = TimeSpan.FromSeconds(5);
}).ToService(ServiceNames.Core);
builder.Services.AddSingleton<PromptStore>();
builder.Services.AddHttpClient(UsageLedger.HttpClientName, (sp, http) =>
{
    FbmcpCOptions o = sp.GetRequiredService<IOptions<FbmcpCOptions>>().Value;
    http.BaseAddress = o.BaseUrl;
    http.Timeout = TimeSpan.FromSeconds(5);
}).ToService(ServiceNames.Core);
builder.Services.AddSingleton<UsageLedger>();

ChatRateLimit.Add(builder.Services, builder.Configuration);

WebApplication app = builder.Build();

// The portal comes through the gateway. fbmcp-c asks for the summaries of its reports, and no user is behind that.
app.UseServiceCallers(new ServiceCallers()
    .AllowLocal("/health")
    .Allow("/v1", ServiceNames.Gateway)
    .Allow("/v1/settings", ServiceNames.Gateway, ServiceNames.Admin)
    .Allow(ReportSummaryEndpoint.Path, ServiceNames.Core));
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
ChatEndpoints.Map(app);
ReportSummaryEndpoint.Map(app);
SettingsEndpoints.Map(app);

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the integration tests.</summary>
public partial class Program;
