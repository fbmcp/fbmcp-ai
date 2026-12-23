// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Tools;
using ModelContextProtocol;

namespace Fbmcp.Admin.Tests;

public class SandboxAndThresholdToolTests
{
    private static JsonElement Json(string json) => JsonElement.Parse(json);

    [Fact]
    public async Task Thresholds_replace_the_whole_set()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK,
            """{"id":"atm","latestRevision":3,"updatedAt":"2026-12-07T00:00:00Z","thresholds":{"failMin":50}}"""));

        JsonNode? saved = await new WorkflowTools(api).SetAttentionThresholds("atm", Json("""{"failMin":50}"""));

        HttpRequestMessage r = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Put, r.Method);
        Assert.Equal("/api/v1/workflows/atm/thresholds", r.RequestUri!.AbsolutePath);
        Assert.Equal("""{"thresholds":{"failMin":50}}""", h.Bodies[0]);
        Assert.Equal(50, (int)saved!["thresholds"]!["failMin"]!);
    }

    [Fact]
    public async Task Thresholds_must_be_an_object()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<McpException>(() => new WorkflowTools(api).SetAttentionThresholds("atm", Json("3")));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task One_revision_and_one_agent_are_read_by_id()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, "{}"));

        await new WorkflowTools(api).GetRevision("atm", 4);
        await new AgentTools(api).GetAgent("lab 1");

        Assert.Equal("/api/v1/workflows/atm/revisions/4", h.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("/api/v1/agents/lab%201", h.Requests[1].RequestUri!.AbsoluteUri[(h.Requests[1].RequestUri!.AbsoluteUri.IndexOf("/api", StringComparison.Ordinal))..]);
    }

    [Fact]
    public async Task The_sandbox_gets_a_multipart_form_and_its_answer_is_shortened()
    {
        string lines = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""{"line":{{i}},"verdict":"matched"}"""));
        string rows = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""{"line":{{i}}}"""));
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, $$"""
            {"status":"ok","lines":{"total":5,"matched":5,"lines":[{{lines}}]},"rows":[{{rows}}],"rowsTotal":5,
             "ruleRows":[],"ruleRowsTotal":0,"events":[{"type":"run.started"}]}
            """));

        JsonNode? result = await new WorkflowTools(api).TestWorkflowConfig(
            Json("""{"parse":{}}"""), "line one\nline two", fileName: "app.log", maxDetail: 2);

        HttpRequestMessage r = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal("/api/v1/sandbox/run", r.RequestUri!.AbsolutePath);
        Assert.Equal("multipart/form-data", r.Content!.Headers.ContentType!.MediaType);
        Assert.Contains("name=config", h.Bodies[0], StringComparison.Ordinal);
        Assert.Contains("""{"parse":{}}""", h.Bodies[0], StringComparison.Ordinal);
        Assert.Contains("name=text", h.Bodies[0], StringComparison.Ordinal);
        Assert.Contains("name=fileName", h.Bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("name=machineName", h.Bodies[0], StringComparison.Ordinal);

        Assert.Equal(2, result!["lines"]!["lines"]!.AsArray().Count);
        Assert.Equal(2, result["rows"]!.AsArray().Count);
        Assert.Equal(5, (int)result["rowsTotal"]!);
        Assert.Null(result["events"]);
        Assert.Contains("5 lines.lines, 5 rows", (string)result["note"]!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[1]", "x", 30)]
    [InlineData("{}", "", 30)]
    [InlineData("{}", "x", 0)]
    public async Task The_sandbox_refuses_bad_arguments_before_calling_fbmcp_c(string config, string text, int maxDetail)
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<McpException>(() => new WorkflowTools(api).TestWorkflowConfig(Json(config), text, maxDetail: maxDetail));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task A_condition_rule_is_tried_on_stored_data()
    {
        (OperatorClient api, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, """{"result":{"total":{"cases":2}}}"""));

        JsonNode? result = await new WorkflowTools(api).PreviewRule("daily", Json("""{"name":"quiet"}"""));

        Assert.Equal("/api/v1/rules/preview", Assert.Single(h.Requests).RequestUri!.AbsolutePath);
        Assert.Equal("""{"workflow":"daily","condition":{"name":"quiet"}}""", h.Bodies[0]);
        Assert.Equal(2, (int)result!["result"]!["total"]!["cases"]!);
        await Assert.ThrowsAsync<McpException>(() => new WorkflowTools(api).PreviewRule("daily", Json("[]")));
        Assert.Single(h.Requests);
    }

    [Fact]
    public async Task A_busy_sandbox_says_to_wait()
    {
        (OperatorClient api, _) = Fake.Operator(_ => (HttpStatusCode.TooManyRequests, ""));

        McpException e = await Assert.ThrowsAsync<McpException>(() => new WorkflowTools(api).TestWorkflowConfig(Json("{}"), "x"));

        Assert.Contains("wait and try again", e.Message, StringComparison.Ordinal);
    }
}
