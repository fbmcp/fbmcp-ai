// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Tests;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Llm;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Tests;

/// <summary>No model is asked before the tokens are set aside, and every call to it is counted.</summary>
public sealed class BudgetTests
{
    private static readonly object Question = new { messages = new[] { new { role = "user", content = "ok?" } } };

    private static ChatResponseUpdate Used(int input, int output) =>
        new(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output })]);

    private static async Task<(HttpStatusCode Status, string Body)> Ask(AssistFactory f)
    {
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", Question);
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    private static string Detail(string problem) => (string)JsonNode.Parse(problem)!["detail"]!;

    [Theory]
    [InlineData(false, true, HttpStatusCode.ServiceUnavailable, UsageLedger.Paused)]
    [InlineData(true, false, HttpStatusCode.TooManyRequests, UsageLedger.MonthReached)]
    public async Task No_model_is_asked_without_a_reservation(bool up, bool monthLeft, HttpStatusCode status, string why)
    {
        using var f = new AssistFactory { UsageUp = up, MonthLeft = monthLeft };
        (HttpStatusCode got, string body) = await Ask(f);
        Assert.Equal((status, why), (got, Detail(body)));

        // The admin's own try of a model too: it costs the same.
        using HttpClient admin = f.Admin();
        foreach (string call in new[] { "test", "check" })
        {
            HttpResponseMessage r = await admin.PostAsJsonAsync("/v1/settings/" + call, new { provider = "openai", baseUrl = "http://llm.test/v1", model = "m" });
            Assert.Contains(why, await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        using HttpClient c = f.CreateClient();
        c.DefaultRequestHeaders.Add(TestCaller.Header, ServiceNames.Core);
        HttpResponseMessage summary = await c.PostAsJsonAsync(ReportSummaryEndpoint.Path, new { title = "Week", facts = "164 errors." });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, why), (summary.StatusCode, Detail(await summary.Content.ReadAsStringAsync())));
        Assert.Empty(f.Model.Seen);
        Assert.Empty(f.Counted);
    }

    /// <summary>The OpenAI client reports a server it cannot reach as one error for each of its tries.</summary>
    [Fact]
    public async Task A_model_that_is_never_reached_is_explained_and_costs_nothing()
    {
        using var f = new AssistFactory();
        using HttpClient admin = f.Admin();
        HttpResponseMessage r = await admin.PostAsJsonAsync("/v1/settings/test", new { provider = "openai", baseUrl = "http://localhost:1/v1", model = "m", apiKey = "none" });
        string body = await r.Content.ReadAsStringAsync();
        Assert.Contains("The server could not be reached.", body, StringComparison.Ordinal);
        CountedAnswer counted = Assert.Single(f.Counted);
        Assert.Equal((0, 0), (counted.Input, counted.Output));

        f.Model.Script.Enqueue(_ => throw new AggregateException(new HttpRequestException("no route")));
        Assert.Contains("could not be reached", (await Ask(f)).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_settlement_is_sent_again()
    {
        using var f = new AssistFactory { LostSettlements = 2 };
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Fine.**"), Used(90, 20)]);
        await Ask(f);
        Assert.Equal(new CountedAnswer("user-1", "elena", "test-model", 150_000, 90, 20), Assert.Single(f.Counted));
    }

    [Fact]
    public async Task A_model_that_does_not_say_what_it_used_counts_as_the_most_it_can_have_used()
    {
        using var f = new AssistFactory();
        f.Model.ReportsUse = false;
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Fine.**")]);
        await Ask(f);
        CountedAnswer a = Assert.Single(f.Counted);
        Assert.Equal(12_000, a.Output);
        Assert.True(a.Input > 1_000, $"The prompt and the tools are longer than {a.Input} tokens.");
    }

    [Fact]
    public async Task An_answer_that_used_its_share_reads_no_more_and_is_written()
    {
        using var f = new AssistFactory();
        ChatResponseUpdate Read() => ScriptedModel.Call(Guid.NewGuid().ToString(), "count_matches", new() { ["workflow"] = "w", ["by"] = "t", ["range"] = "last_7d" });
        f.Model.Script.Enqueue(_ => [Read(), Used(80_000, 100)]);
        f.Model.Script.Enqueue(_ => [Read(), Used(80_000, 100)]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**T1 leads.**"), Used(500, 10)]);
        (_, string body) = await Ask(f);
        Assert.Contains("T1 leads", body, StringComparison.Ordinal);
        Assert.Equal(0, f.Model.ToolCounts[^1]);
        Assert.Equal((3, 160_710), (f.Model.Seen.Count, f.Counted.Sum(c => c.Input + c.Output)));
    }

    [Fact]
    public async Task A_refused_call_counts_nothing_and_a_broken_one_counts()
    {
        foreach ((Exception failure, bool counts) in new (Exception, bool)[]
        {
            (new HttpRequestException("refused", null, HttpStatusCode.Unauthorized), false),
            (new HttpRequestException(HttpRequestError.ConnectionError), false),
            (new AggregateException(new HttpRequestException(HttpRequestError.ConnectionError)), false),
            (new HttpRequestException(HttpRequestError.ResponseEnded), true),
            (new OperationCanceledException(), true),
        })
        {
            using var model = new ScriptedModel { Failure = failure };
            var meter = new TokenMeter(1_000);
            using var metered = new MeteredModel(model, meter);
            await Assert.ThrowsAnyAsync<Exception>(() => metered.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello there")], new ChatOptions { MaxOutputTokens = 50 }));
            Assert.Equal(counts, meter.Output == 50);
            Assert.Equal(counts, meter.Input > 0);
        }
    }

    [Fact]
    public async Task A_stopped_answer_counts()
    {
        using var model = new ScriptedModel();
        model.Script.Enqueue(_ => [ScriptedModel.Say("One"), ScriptedModel.Say("two"), Used(5, 5)]);
        var meter = new TokenMeter(1_000);
        using var metered = new MeteredModel(model, meter);
        await foreach (ChatResponseUpdate _ in metered.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Hello there")], new ChatOptions { MaxOutputTokens = 50 }))
        {
            break;
        }
        Assert.Equal((5, 50), (meter.Input, meter.Output));
    }

    [Fact]
    public async Task Someone_without_a_role_cannot_ask()
    {
        using var f = new AssistFactory();
        using HttpClient c = f.SignedIn("fbmcp-assist", "none");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/v1/chat", Question)).StatusCode);
        Assert.Empty(f.Model.Seen);
    }
}
