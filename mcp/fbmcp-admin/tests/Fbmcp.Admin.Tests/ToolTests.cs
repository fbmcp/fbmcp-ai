// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Auth;
using Fbmcp.Admin.Tools;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Fbmcp.Admin.Tests;

public class WorkflowToolTests
{
    private static JsonElement Config(string json) => JsonElement.Parse(json);

    [Fact]
    public async Task Saving_a_config_sends_the_etag_so_it_lands_only_on_that_revision()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK,
            """{"workflowId":"atm-errors","revision":"8","eTag":"\"r8\"","warnings":["rules[0]: unknown outcome"]}"""));
        var tools = new WorkflowTools(api);

        SavedOut saved = await tools.SaveWorkflowConfig("atm-errors", Config("""{"parse":{},"rules":[]}"""), "\"r7\"");

        HttpRequestMessage r = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Put, r.Method);
        Assert.Equal("/api/v1/workflows/atm-errors/config", r.RequestUri!.AbsolutePath);
        Assert.Equal("\"r7\"", Assert.Single(r.Headers.GetValues("If-Match")));
        Assert.False(r.Headers.Contains("If-None-Match"));
        Assert.Equal("""{"config":{"parse":{},"rules":[]}}""", h.Bodies[0]);
        Assert.Equal("8", saved.Revision!.ToString());
        Assert.Equal("\"r8\"", saved.ETag);
        Assert.Equal(["rules[0]: unknown outcome"], saved.Warnings);
    }

    [Fact]
    public async Task Without_an_etag_it_only_creates_a_new_workflow()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, """{"revision":1,"eTag":"\"r1\"","warnings":[]}"""));

        await new WorkflowTools(api).SaveWorkflowConfig("new-wf", Config("{}"));

        Assert.Equal("*", Assert.Single(h.Requests[0].Headers.GetValues("If-None-Match")));
    }

    [Fact]
    public async Task A_newer_revision_is_explained_so_the_model_reads_again()
    {
        (OperatorClient api, _) = Fake.Operator(_ => (HttpStatusCode.PreconditionFailed, ""));

        McpException e = await Assert.ThrowsAsync<McpException>(() =>
            new WorkflowTools(api).SaveWorkflowConfig("w", Config("{}"), "\"r1\""));

        Assert.Contains("read it again", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_config_must_be_an_object()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<McpException>(() => new WorkflowTools(api).SaveWorkflowConfig("w", Config("[1]"), "\"r1\""));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Revisions_leave_the_configs_out()
    {
        (OperatorClient api, _) = Fake.Operator(_ => (HttpStatusCode.OK,
            """[{"revision":2,"updatedBy":"elena","config":{"big":true}},{"revision":1,"updatedBy":"agent","config":{}}]"""));

        JsonArray list = await new WorkflowTools(api).ListRevisions("w");

        Assert.Equal(2, list.Count);
        Assert.All(list, r => Assert.Null(r!["config"]));
        Assert.Equal("elena", list[0]!["updatedBy"]!.GetValue<string>());
    }

    [Fact]
    public async Task Workflows_are_read_page_by_page_even_when_numbers_come_as_strings()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(r => (HttpStatusCode.OK, r.RequestUri!.Query.Contains("page=1&", StringComparison.Ordinal)
            ? """{"items":[{"id":"a"}],"page":"1","pageSize":"500","total":"2"}"""
            : """{"items":[{"id":"b"}],"page":"2","pageSize":"500","total":"2"}"""));

        JsonArray all = await new WorkflowTools(api).ListWorkflows();

        Assert.Equal(["a", "b"], all.Select(w => w!["id"]!.GetValue<string>()));
        Assert.Equal(2, h.Requests.Count);
    }
}

public class AgentAndLicenseToolTests
{
    [Fact]
    public async Task Disable_and_enable_post_to_the_agent()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.NoContent, ""));
        var tools = new AgentTools(api);

        await tools.DisableAgent("agent 1");
        await tools.EnableAgent("agent 1");

        Assert.Equal(["/api/v1/agents/agent%201/disable", "/api/v1/agents/agent%201/enable"], h.Requests.Select(r => r.RequestUri!.AbsolutePath));
        Assert.All(h.Requests, r => Assert.Equal(HttpMethod.Post, r.Method));
    }

    [Fact]
    public async Task A_missing_role_is_said_in_words()
    {
        (OperatorClient api, _) = Fake.Operator(_ => (HttpStatusCode.Forbidden, ""));

        McpException e = await Assert.ThrowsAsync<McpException>(() => new AgentTools(api).RevokeCredential("c1"));

        Assert.Contains("lacks the role", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_credential_is_issued_with_its_name_and_expiry()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.Created, """{"credential":{"id":"c1"},"token":"fbw_once"}"""));

        JsonNode? issued = await new AgentTools(api).IssueCredential("a1", "atm-17", new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)));

        Assert.Equal("""{"name":"atm-17","expiresAt":"2026-12-31T22:00:00Z"}""", h.Bodies[0]);
        Assert.Equal("fbw_once", issued!["token"]!.GetValue<string>());
    }

    [Fact]
    public async Task Licenses_are_only_for_fbmcp_c_or_daph()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, """{"product":"daph","state":"valid"}"""));
        var tools = new LicenseTools(api);

        await Assert.ThrowsAsync<McpException>(() => tools.UploadLicense("fbmcp-w", "x"));
        await tools.UploadLicense("DAPH", "lic-text");

        HttpRequestMessage r = Assert.Single(h.Requests);
        Assert.Equal("/api/v1/licenses/daph", r.RequestUri!.AbsolutePath);
        Assert.Equal("""{"token":"lic-text"}""", h.Bodies[0]);
    }
}

public class AiModeToolTests
{
    [Fact]
    public async Task Switching_off_deletes_the_settings()
    {
        (AssistClient assist, FakeHandler h) = Fake.Assist(_ => (HttpStatusCode.OK, """{"enabled":false,"apiKeySet":false}"""));

        JsonNode? off = await new AiModeTools(assist).SwitchAiOff();

        HttpRequestMessage r = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Delete, r.Method);
        Assert.Equal("/v1/settings", r.RequestUri!.AbsolutePath);
        Assert.False(off!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_model_change_sends_only_the_fields_given()
    {
        (AssistClient assist, FakeHandler h) = Fake.Assist(_ => (HttpStatusCode.OK, """{"enabled":true}"""));

        await new AiModeTools(assist).SetAiModel(provider: "OpenAI", baseUrl: "http://localhost:8081/v1", model: "qwen3-8b");

        Assert.Equal(HttpMethod.Put, h.Requests[0].Method);
        Assert.Equal("""{"provider":"openai","baseUrl":"http://localhost:8081/v1","model":"qwen3-8b"}""", h.Bodies[0]);
    }

    [Fact]
    public async Task Only_admins_is_said_plainly()
    {
        (AssistClient assist, _) = Fake.Assist(_ => (HttpStatusCode.Forbidden, ""));

        McpException e = await Assert.ThrowsAsync<McpException>(() => new AiModeTools(assist).GetAiMode());

        Assert.Contains("Only fbmcp-c admins", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_fbmcp_assist_the_tools_say_so()
    {
        (AssistClient assist, FakeHandler h) = Fake.Assist(_ => (HttpStatusCode.OK, "{}"), configured: false);

        McpException e = await Assert.ThrowsAsync<McpException>(() => new AiModeTools(assist).GetAiMode());

        Assert.Contains("fbmcp-assist is not configured", e.Message, StringComparison.Ordinal);
        Assert.Empty(h.Requests);
    }
}

public class TokenExchangerTests
{
    private static async Task<string> ExchangeBody(Uri? assist)
    {
        var h = new FakeHandler(_ => (HttpStatusCode.OK, """{"access_token":"t","expires_in":300}"""));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var x = new TokenExchanger(new HttpClient(h),
            Options.Create(new KeycloakOptions { Authority = "http://kc/realms/fbmcp", ClientSecret = "s" }),
            Options.Create(new AssistOptions { BaseUrl = assist }), cache);
        Assert.Equal("t", await x.ExchangeAsync("caller", CancellationToken.None));
        return h.Bodies[0];
    }

    [Fact]
    public async Task One_token_serves_fbmcp_c_and_fbmcp_assist()
    {
        string body = await ExchangeBody(new Uri("http://fbmcp-assist:5100"));
        Assert.Contains("audience=fbmcp-c&", body, StringComparison.Ordinal);
        Assert.EndsWith("audience=fbmcp-assist", body, StringComparison.Ordinal);
        Assert.Contains("client_id=fbmcp-admin", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_fbmcp_assist_only_fbmcp_c_is_asked_for()
    {
        string body = await ExchangeBody(null);
        Assert.DoesNotContain("fbmcp-assist", body, StringComparison.Ordinal);
    }
}

public class AdminRolesTests
{
    private static System.Security.Claims.ClaimsPrincipal User(string resourceAccess) =>
        new(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("resource_access", resourceAccess)], "test"));

    [Theory]
    [InlineData("""{"fbmcp-c":{"roles":["operator","viewer"]}}""", true)]
    [InlineData("""{"fbmcp-c":{"roles":["admin"]}}""", true)]
    [InlineData("""{"fbmcp-c":{"roles":["viewer"]}}""", false)]
    [InlineData("""{"other":{"roles":["admin"]}}""", false)]
    [InlineData("not json", false)]
    public void Only_operators_and_admins_may_use_the_server(string resourceAccess, bool allowed) =>
        Assert.Equal(allowed, Fbmcp.Admin.AdminRoles.Allowed(User(resourceAccess)));

    [Fact]
    public void A_token_without_roles_is_refused() =>
        Assert.False(Fbmcp.Admin.AdminRoles.Allowed(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity())));
}
