// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Fbmcp.Assist.Chat;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Tests;

/// <summary>The summary of an automatic report: only for fbmcp-c, only from the report, only with its numbers (docs/api.md).</summary>
public class ReportSummaryTests
{
    private const string Facts = "Summary\n**6 outages, 12 hours in all.** The week before: 2.\nTerminal | Errors\nT1 | 1,204\nT3 | 100";

    private static async Task<(HttpStatusCode Status, JsonObject Body)> Ask(AssistFactory f, string? secret = "test-internal", string facts = Facts, string preset = "monitoring")
    {
        using HttpClient c = f.CreateClient();
        if (secret is not null) c.DefaultRequestHeaders.Add(ReportSummaryEndpoint.SecretHeader, secret);
        using HttpResponseMessage r = await c.PostAsJsonAsync(ReportSummaryEndpoint.Path, new { preset, title = "ATMs: weekly report, 9–15 Nov 2026", facts, notes = "Call us the ATM desk." });
        string text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static void Says(AssistFactory f, params string[] texts)
    {
        foreach (string t in texts)
        {
            f.Model.Answers.Enqueue(new ChatResponse(new ChatMessage(ChatRole.Assistant, t)) { Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 } });
        }
    }

    [Theory]
    [InlineData("**6 outages**, up from two. T1 leads with 1204 errors.", "")]
    [InlineData("One of the terminals, T1, had 1,204.0 errors on 9 Nov.", "")]
    [InlineData("T7 had 1,300 errors and seven outages.", "T7, 1,300, seven")]
    [InlineData("Errors rose 1.2k.", "1.2k")]
    [InlineData("About 12.5 hours.", "12.5")]
    public void Numbers_and_names_must_be_in_the_facts(string text, string unknown) =>
        Assert.Equal(unknown, string.Join(", ", NumberCheck.Unknown(text, "9–15 Nov 2026\n" + Facts)));

    [Fact]
    public async Task It_writes_from_the_report_without_tools_and_counts_the_tokens()
    {
        await using var f = new AssistFactory();
        Says(f, "**T1 needs a visit:** 1,204 errors.");
        (HttpStatusCode status, JsonObject body) = await Ask(f);
        Assert.Equal((HttpStatusCode.OK, "**T1 needs a visit:** 1,204 errors.", "test-model"), (status, body["text"]!.GetValue<string>(), body["model"]!.GetValue<string>()));
        Assert.Equal(0, Assert.Single(f.Model.ToolCounts));
        Assert.Empty(f.Query.Domains);
        List<ChatMessage> seen = Assert.Single(f.Model.Seen);
        Assert.Contains("Call us the ATM desk.", seen[0].Text, StringComparison.Ordinal);
        Assert.Contains("T1 | 1,204", seen[1].Text, StringComparison.Ordinal);
        using HttpClient admin = f.Admin();
        JsonArray usage = (await admin.GetFromJsonAsync<JsonArray>("/v1/usage"))!;
        Assert.Equal(("Scheduled reports", 100), (usage[0]!["userName"]!.GetValue<string>(), usage[0]!["inputTokens"]!.GetValue<int>()));
    }

    [Fact]
    public async Task A_made_up_number_gets_one_retry_and_is_then_refused()
    {
        await using var f = new AssistFactory();
        Says(f, "Errors rose to 9,999.", "**6 outages.**");
        Assert.Equal(HttpStatusCode.OK, (await Ask(f)).Status);
        Assert.Contains("9,999", f.Model.Seen[1][^1].Text, StringComparison.Ordinal);

        Says(f, "Errors rose to 9,999.", "Errors rose to 8,888.");
        (HttpStatusCode status, JsonObject body) = await Ask(f);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("8,888", body["detail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_right_secret_opens_it_and_a_users_token_does_not()
    {
        await using var f = new AssistFactory();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ask(f, secret: null)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ask(f, secret: "test-secret")).Status); // fbmcp-a's is another one.
        using HttpClient admin = f.Admin();
        using HttpResponseMessage signedIn = await admin.PostAsJsonAsync(ReportSummaryEndpoint.Path, new { facts = Facts });
        Assert.Equal(HttpStatusCode.Unauthorized, signedIn.StatusCode);
        await using var closed = new AssistFactory { InternalSecret = "" };
        Assert.Equal(HttpStatusCode.NotFound, (await Ask(closed, secret: "")).Status);
        Assert.Empty(f.Model.Seen);
    }

    [Fact]
    public async Task It_says_when_ai_is_off_the_request_is_wrong_or_the_model_ran_out()
    {
        await using var off = new AssistFactory { Configured = false };
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(off)).Status);
        await using var f = new AssistFactory();
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(f, facts: "")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(f, facts: new string('x', ReportSummaryEndpoint.MaxFacts + 1))).Status);
        f.Model.Answers.Enqueue(new ChatResponse(new ChatMessage(ChatRole.Assistant, "6 out")) { FinishReason = ChatFinishReason.Length });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Ask(f)).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Ask(f)).Status); // The model throws.
        // No model server: the OpenAI client gives its error after its retries.
        f.Model.Failure = new AggregateException("Retry failed after 4 tries.", new HttpRequestException("Network is unreachable"));
        (HttpStatusCode status, JsonObject body) = await Ask(f);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "The model did not answer."), (status, body["detail"]!.GetValue<string>()));
    }
}
