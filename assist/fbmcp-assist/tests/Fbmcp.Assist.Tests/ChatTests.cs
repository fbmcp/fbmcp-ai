// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Tests;
using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Fbmcp.Assist.Chat;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Tests;

public class ChatTests
{
    private static readonly object Question = new { messages = new[] { new { role = "user", content = "Who's booking less than last week?" } } };

    private static Dictionary<string, object?> TileArgs(string range = "last_7d") =>
        new() { ["kind"] = "terminals", ["title"] = "Errors per terminal", ["range"] = range, ["compare"] = "previousPeriod", ["workflow"] = null };

    private static async Task<List<(string Event, string Data)>> Ask(AssistFactory f, object body)
    {
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/event-stream", r.Content.Headers.ContentType!.MediaType);
        return Sse.Parse(await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_answer_streams_steps_a_checked_tile_text_and_done()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c1", "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c2", "propose_tile", new(TileArgs()) { ["width"] = "full" })]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("Mostly one terminal. "), ScriptedModel.Say("T1 has 164 matches, last 7 days.")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["step", "tile", "text", "text", "done"], events.Select(e => e.Event));
        Assert.Equal("Counting matches, per terminal, errors, last_7d", JsonNode.Parse(events[0].Data)!["text"]!.GetValue<string>());
        JsonNode tile = JsonNode.Parse(events[1].Data)!;
        Assert.Equal(12, tile["width"]!.GetValue<int>());
        Assert.Equal(10, tile["spec"]!["limit"]!.GetValue<int>());
        Assert.StartsWith("t", tile["id"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(1, JsonNode.Parse(events[4].Data)!["tiles"]!.GetValue<int>());
        Assert.Equal(1, f.Query.Calls);

        // The tile check went to fbmcp-c as the user, without width and without null fields.
        HttpRequestMessage check = Assert.Single(f.FbmcpC.Requests);
        Assert.Equal("/api/v1/tiles/check", check.RequestUri!.AbsolutePath);
        Assert.Equal("token-for-fbmcp-c", check.Headers.Authorization!.Parameter);
        JsonObject sent = JsonNode.Parse(f.FbmcpC.Bodies[0])!.AsObject();
        Assert.False(sent.ContainsKey("width"));
        Assert.False(sent.ContainsKey("workflow"));
        Assert.Equal("previousPeriod", sent["compare"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_question_with_two_parts_gets_two_tiles_from_one_round()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ =>
        [
            ScriptedModel.Call("c1", "propose_tile", new(TileArgs()) { ["width"] = "half" }),
            ScriptedModel.Call("c2", "propose_tile", new() { ["kind"] = "timeline", ["title"] = "Exceptions per day", ["range"] = "last_7d", ["width"] = "half" }),
        ]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("Here are both.")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["tile", "tile", "text", "done"], events.Select(e => e.Event));
        Assert.All(events.Take(2), e => Assert.Equal(6, JsonNode.Parse(e.Data)!["width"]!.GetValue<int>()));
        Assert.Equal(2, JsonNode.Parse(events[3].Data)!["tiles"]!.GetValue<int>());
    }

    [Fact]
    public async Task Text_after_a_tool_call_starts_a_new_paragraph()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("T1 had the most."), ScriptedModel.Call("c1", "propose_tile", TileArgs())]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say(" Here is the chart.")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        string text = string.Concat(events.Where(e => e.Event == "text").Select(e => JsonNode.Parse(e.Data)!["delta"]!.GetValue<string>()));
        Assert.Equal("T1 had the most.\n\nHere is the chart.", text);
    }

    [Fact]
    public async Task A_wrong_tile_goes_back_to_the_model_with_the_fields_to_fix()
    {
        using var f = new AssistFactory();
        f.Check = body => body.Contains("someday", StringComparison.Ordinal)
            ? (HttpStatusCode.BadRequest, """{"title":"One or more validation errors occurred.","errors":{"range":["today, yesterday, last_week, last_Nd or last_Nh"]}}""")
            : (HttpStatusCode.OK, body);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c1", "propose_tile", TileArgs("someday"))]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c2", "propose_tile", TileArgs())]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("Here it is.")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["tile", "text", "done"], events.Select(e => e.Event));
        FunctionResultContent fix = f.Model.Seen[1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single();
        Assert.Contains("range: today, yesterday", fix.Result!.ToString(), StringComparison.Ordinal);
        Assert.Contains("Fix these fields", fix.Result!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_system_prompt_has_the_date_and_the_dashboard()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("Hi.")]);

        await Ask(f, new
        {
            messages = new[] { new { role = "user", content = "Hi" } },
            dashboard = new
            {
                title = "October pace",
                tiles = new[] { new { title = "On the books", kind = "total", scope = "total · bookings · last_7d" } },
            },
        });

        ChatMessage system = f.Model.Seen[0][0];
        Assert.Equal(ChatRole.System, system.Role);
        Assert.Contains("Today is ", system.Text, StringComparison.Ordinal);
        Assert.Contains("# The open dashboard \"October pace\"\n- On the books (total · bookings · last_7d)", system.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_model_ends_the_stream_with_an_error_event()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => throw new HttpRequestException("connection refused"));

        List<(string Event, string Data)> events = await Ask(f, Question);

        (string name, string data) = Assert.Single(events);
        Assert.Equal("error", name);
        Assert.Contains("could not be reached", data, StringComparison.Ordinal);
        Assert.DoesNotContain("connection refused", data, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bad_requests_are_validation_problems()
    {
        using var f = new AssistFactory();
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", new { messages = new[] { new { role = "assistant", content = "x" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("the last message is the user's", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_user_may_send_only_so_many_turns_a_minute()
    {
        using var f = new AssistFactory();
        using var limited = f.WithWebHostBuilder(b => b.UseSetting("RateLimit:ChatPerMinute", "2"));
        using HttpClient c = limited.CreateClient();
        c.DefaultRequestHeaders.Authorization = f.SignedIn().DefaultRequestHeaders.Authorization;
        var bad = new { messages = new[] { new { role = "assistant", content = "x" } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/chat", bad)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/chat", bad)).StatusCode);
        using HttpResponseMessage third = await c.PostAsJsonAsync("/v1/chat", bad);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Calls_need_a_token_for_this_service()
    {
        using var f = new AssistFactory();
        using HttpClient anonymous = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/v1/chat", Question)).StatusCode);
        using HttpClient wrongAudience = f.SignedIn("fbmcp-c");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongAudience.GetAsync("/v1/info")).StatusCode);
        using HttpClient health = f.CreateClient();
        health.DefaultRequestHeaders.Add(TestCaller.Header, TestCaller.Local);
        Assert.Equal(HttpStatusCode.OK, (await health.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Info_says_which_model_and_whether_it_is_in_the_cloud()
    {
        using var f = new AssistFactory();
        using HttpClient c = f.SignedIn();
        JsonObject info = (await c.GetFromJsonAsync<JsonObject>("/v1/info"))!;
        Assert.Equal("openai", info["provider"]!.GetValue<string>());
        Assert.Equal("test-model", info["model"]!.GetValue<string>());
        Assert.False(info["cloud"]!.GetValue<bool>());
    }

    [Fact]
    public async Task An_answer_of_only_notes_is_asked_again_once()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("[Data read: Looking up the workflows]\n[Tiles shown: total (errors)]")]);
        IList<ChatMessage>? retried = null;
        f.Model.Script.Enqueue(seen =>
        {
            retried = seen;
            return [ScriptedModel.Call("c1", "propose_tile", TileArgs())];
        });
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Mostly one terminal.**")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["text", "tile", "text", "done"], events.Select(e => e.Event));
        Assert.Equal(ChatEndpoints.Nudge, retried![^1].Text);
        Assert.StartsWith("\n\n", JsonNode.Parse(events[2].Data)!["delta"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_real_answer_is_not_asked_again()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**No data in the last 7 days.**")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["text", "done"], events.Select(e => e.Event));
        Assert.Empty(f.Model.Script);
    }

    [Fact]
    public async Task An_answer_that_ends_on_a_plan_is_asked_again_once()
    {
        // The model read data, said what it would do next, and stopped: the user saw no finding and no tile.
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("I'll check the workflows."), ScriptedModel.Call("c1", "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("I'll treat \"latest\" as the last 7 days. I'll compare totals with the previous week.")]);
        IList<ChatMessage>? retried = null;
        f.Model.Script.Enqueue(seen =>
        {
            retried = seen;
            return [ScriptedModel.Call("c2", "propose_tile", TileArgs())];
        });
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Mostly one terminal.**")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["text", "step", "text", "tile", "text", "done"], events.Select(e => e.Event));
        Assert.Equal(ChatEndpoints.Nudge, retried![^1].Text);
        Assert.Empty(f.Model.Script);
    }

    [Fact]
    public async Task A_tile_and_a_plan_at_the_end_is_asked_again()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c1", "propose_tile", TileArgs())]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("Next, I'll add the timeline and the categories.")]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Mostly one terminal.**")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Equal(["tile", "text", "text", "done"], events.Select(e => e.Event));
        Assert.Empty(f.Model.Script);
    }

    [Theory]
    [InlineData("I'll compare totals with the previous week.", true)]
    [InlineData("Let me break it down per terminal.\n\nI will check the categories.", true)]
    [InlineData("**Errors are up 12%.** I'll keep an eye on T-013.", false)]
    [InlineData("Errors are up 12% in the last 7 days.", false)]
    [InlineData("", false)]
    public void IsPlanOnly_finds_answers_that_only_announce_work(string text, bool expected) =>
        Assert.Equal(expected, ChatEndpoints.IsPlanOnly(text));

    [Theory]
    [InlineData("", false)]
    [InlineData("[Data read: x]\n[Tiles shown: y]", false)]
    [InlineData("Follow-up: Which terminals?", false)]
    [InlineData("**Yes.** 12 more.\nFollow-up: Why?", true)]
    [InlineData("I'll treat \"latest\" as the last 7 days.", false)]
    public void HasAnswer_ignores_what_daph_hides(string text, bool expected) =>
        Assert.Equal(expected, ChatEndpoints.HasAnswer(text));

    [Fact]
    public async Task The_call_after_the_last_round_gets_no_tools_so_it_must_write()
    {
        using var f = new AssistFactory();
        for (int i = 0; i < 6; i++)
        {
            string id = "c" + i;
            f.Model.Script.Enqueue(_ => [ScriptedModel.Call(id, "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        }
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**Done.** Here is the finding.")]);

        await Ask(f, Question);

        Assert.Equal(7, f.Model.ToolCounts.Count);
        Assert.All(f.Model.ToolCounts.Take(6), n => Assert.True(n > 0));
        Assert.Equal(0, f.Model.ToolCounts[6]);
    }

    [Fact]
    public async Task An_answer_cut_off_by_the_output_limit_says_so()
    {
        using var f = new AssistFactory();
        f.Model.Script.Enqueue(_ => [new(ChatRole.Assistant, [new TextReasoningContent("thinking")]) { FinishReason = ChatFinishReason.Length }]);
        f.Model.Script.Enqueue(_ => [new(ChatRole.Assistant, [new TextReasoningContent("thinking")]) { FinishReason = ChatFinishReason.Length }]);

        var events = await Ask(f, Question);

        Assert.Contains(events, e => e.Event == "error" && e.Data.Contains("ran out of output tokens"));
    }

    [Fact]
    public async Task A_retry_gets_only_the_model_calls_the_first_run_left()
    {
        // MaxToolRounds is 6, so an answer makes at most 7 model calls: 6 rounds of tools and a last one that must
        // write. The first run uses 5 (4 reads, then only notes); the retry gets 1 round and its last call: 7 in all.
        using var f = new AssistFactory();
        for (int i = 0; i < 4; i++)
        {
            string id = "c" + i;
            f.Model.Script.Enqueue(_ => [ScriptedModel.Call(id, "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        }
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("[Data read: Counting matches]")]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("r1", "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("r2", "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("never asked")]);

        await Ask(f, Question);

        Assert.Equal(5, f.Query.Calls); // 4 reads, and 1 in the retry: the last call's read was not run
        Assert.Single(f.Model.Script); // 7 calls in all: the 8th was never made
    }

    [Fact]
    public async Task No_retry_when_the_first_run_used_the_whole_budget()
    {
        using var f = new AssistFactory();
        for (int i = 0; i < 5; i++)
        {
            string id = "c" + i;
            f.Model.Script.Enqueue(_ => [ScriptedModel.Call(id, "count_matches", new() { ["workflow"] = "errors", ["by"] = "terminal", ["range"] = "last_7d" })]);
        }
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("[Data read: Counting matches]")]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("never asked")]);

        List<(string Event, string Data)> events = await Ask(f, Question);

        Assert.Single(f.Model.Script);
        Assert.Equal("done", events[^1].Event);
    }
}
