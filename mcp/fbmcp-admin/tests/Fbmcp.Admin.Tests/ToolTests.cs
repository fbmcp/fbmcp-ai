// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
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
        (OperatorClient api, FakeHandler h) = Fake.Operator(r => (HttpStatusCode.OK, r.Method == HttpMethod.Get
            ? """{"eTag":"\"r7\"","config":{"parse":{}}}"""
            : """{"workflowId":"atm-errors","revision":"8","eTag":"\"r8\"","warnings":["rules[0]: unknown outcome"]}"""));
        var tools = new WorkflowTools(api);

        SavedOut asked = await tools.SaveWorkflowConfig("atm-errors", Config("""{"parse":{},"rules":[]}"""), "\"r7\"");
        SavedOut saved = await tools.SaveWorkflowConfig("atm-errors", Config("""{"rules":[],"parse":{}}"""), "\"r7\"", asked.Confirmation);

        HttpRequestMessage r = Assert.Single(h.Requests, r => r.Method == HttpMethod.Put);
        Assert.Equal("/api/v1/workflows/atm-errors/config", r.RequestUri!.AbsolutePath);
        Assert.Equal("\"r7\"", Assert.Single(r.Headers.GetValues("If-Match")));
        Assert.False(r.Headers.Contains("If-None-Match"));
        Assert.Equal("""{"config":{"rules":[],"parse":{}}}""", h.Bodies[^1]);
        Assert.Equal("8", saved.Revision!.ToString());
        Assert.Equal("\"r8\"", saved.ETag);
        Assert.Equal(["rules[0]: unknown outcome"], saved.Warnings);
    }

    [Fact]
    public async Task Without_an_etag_it_only_creates_a_new_workflow()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, """{"revision":1,"eTag":"\"r1\"","warnings":[]}"""));
        var tools = new WorkflowTools(api);

        SavedOut asked = await tools.SaveWorkflowConfig("new-wf", Config("""{"id":"new-wf"}"""));
        await tools.SaveWorkflowConfig("new-wf", Config("""{"id":"new-wf"}"""), confirmation: asked.Confirmation);

        Assert.Equal("*", Assert.Single(Assert.Single(h.Requests).Headers.GetValues("If-None-Match")));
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
    public async Task A_missing_permission_is_said_in_words()
    {
        (OperatorClient api, _) = Fake.Operator(_ => (HttpStatusCode.Forbidden, ""));

        McpException e = await Assert.ThrowsAsync<McpException>(() => new AgentTools(api).RevokeCredential("c1"));

        Assert.Contains("lacks the permission", e.Message, StringComparison.Ordinal);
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

        await new AiModeTools(assist).SetAiModel(baseUrl: "http://localhost:8081/v1", model: "qwen3-8b");

        Assert.Equal(HttpMethod.Put, h.Requests[0].Method);
        Assert.Equal("""{"baseUrl":"http://localhost:8081/v1","model":"qwen3-8b"}""", h.Bodies[0]);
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

public class GuestAiToolTests
{
    [Fact]
    public async Task Each_tool_calls_its_route_with_only_the_fields_given()
    {
        (GuestAiTools tools, FakeHandler h) = Fake.Guests(_ => (HttpStatusCode.OK, """{"mode":"off"}"""));

        JsonNode? now = await tools.GetGuestAi("reviews");
        await tools.SetGuestAiModel("Reviews", baseUrl: "https://models.example/v1", model: "m", replyModel: "", parallel: 4);
        await tools.TestGuestAiModel("reviews", thinkingTokens: 0);
        await tools.ListGuestAiModels("reviews", apiKey: "k");
        await tools.SwitchGuestAi("reviews", on: true, hosts: ["models.example"]);
        await tools.SwitchGuestAi("reviews", on: false);
        await tools.DeleteGuestAiModel("reviews");

        Assert.Equal("off", now!["choice"]!["mode"]!.GetValue<string>());
        Assert.Equal([
            "GET /api/v1/ai/reviews ", "GET /api/v1/ai/reviews/model ",
            """PUT /api/v1/ai/reviews/model {"baseUrl":"https://models.example/v1","model":"m","replyModel":"","parallel":4}""",
            """POST /api/v1/ai/reviews/model/test {"thinkingTokens":0}""",
            """POST /api/v1/ai/reviews/model/list {"apiKey":"k"}""",
            """PUT /api/v1/ai/reviews {"mode":"on","hosts":["models.example"]}""", """PUT /api/v1/ai/reviews {"mode":"off"}""",
            "DELETE /api/v1/ai/reviews/model ",
        ], h.Requests.Select((r, i) => $"{r.Method} {r.RequestUri!.AbsolutePath} {h.Bodies[i]}"));
    }

    [Fact]
    public async Task What_cannot_be_done_is_said_plainly()
    {
        (GuestAiTools tools, FakeHandler h) = Fake.Guests(_ => (HttpStatusCode.Forbidden, ""));

        Assert.Contains("Only admins", (await Assert.ThrowsAsync<McpException>(() => tools.GetGuestAi("reviews"))).Message, StringComparison.Ordinal);
        h.Requests.Clear();
        Assert.Contains("fbmcp-messages is not configured", (await Assert.ThrowsAsync<McpException>(() => tools.GetGuestAi("messages"))).Message, StringComparison.Ordinal);
        Assert.Contains("reviews or messages", (await Assert.ThrowsAsync<McpException>(() => tools.GetGuestAi("bookings"))).Message, StringComparison.Ordinal);
        // Nobody switches it on without naming where the texts go.
        Assert.Contains("name the servers", (await Assert.ThrowsAsync<McpException>(() => tools.SwitchGuestAi("reviews", on: true))).Message, StringComparison.Ordinal);
        Assert.Empty(h.Requests);
    }
}
