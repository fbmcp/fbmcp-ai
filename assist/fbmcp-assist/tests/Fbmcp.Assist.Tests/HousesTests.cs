// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Tools;

namespace Fbmcp.Assist.Tests;

/// <summary>Questions about the user's own houses: their own rules and tools, apart from the workflows.</summary>
public class HousesTests
{
    private const string Url = "http://houses.test/mcp";

    private static object Question(string? mode = null) => new
    {
        messages = new[] { new { role = "user", content = "Which rents are unpaid?" } },
        scope = new { preset = "houses", workspace = "Your houses", entity = "Sea view (house id 3f2b)" },
        mode,
    };

    private static async Task<List<(string Event, string Data)>> Ask(AssistFactory f)
    {
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", Question());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return Sse.Parse(await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("small")]
    [InlineData("large")]
    public async Task An_answer_reads_the_houses_only_and_shows_no_tiles(string profile)
    {
        using var f = new AssistFactory { HousesUrl = Url, Cloud = false, Profile = profile };
        f.Model.Script.Enqueue(_ => [ScriptedModel.Call("c1", "list_tenancies", [])]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**One rent is late.** Omar, Sea view.")]);

        List<(string Event, string Data)> events = await Ask(f);

        Assert.Equal(["step", "text", "done"], events.Select(e => e.Event));
        Assert.Equal("Checking tenants and rents", JsonNode.Parse(events[0].Data)!["text"]!.GetValue<string>());
        Assert.Equal(["houses"], f.Query.Domains);
        Assert.Equal(1, f.Model.ToolCounts[0]); // no propose_tile
        Assert.Empty(f.FbmcpCPrompts.Requests); // the installation's notes are for dashboards

        string system = f.Model.Seen[0][0].Text;
        Assert.StartsWith(Verticals.Houses.Module, system, StringComparison.Ordinal);
        Assert.Contains("looking at one house: Sea view (house id 3f2b).", system, StringComparison.Ordinal);
        Assert.DoesNotContain("workflow", system, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("propose_tile", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_answer_is_asked_again_without_a_word_on_tiles()
    {
        using var f = new AssistFactory { HousesUrl = Url, Cloud = false };
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("I'll check the rents.")]);
        f.Model.Script.Enqueue(_ => [ScriptedModel.Say("**No rent is late.**")]);

        await Ask(f);

        Assert.Equal(ChatEndpoints.NudgeHouses, f.Model.Seen[1][^1].Text);
    }

    [Fact]
    public async Task Houses_that_cannot_be_read_are_said_in_plain_words()
    {
        using var f = new AssistFactory { HousesUrl = Url, Cloud = false };
        f.Query.Failure = new HttpRequestException("refused", null, HttpStatusCode.Unauthorized);

        (string name, string data) = Assert.Single(await Ask(f));

        Assert.Equal("error", name);
        Assert.Equal("Your houses or the model could not be reached. Try again in a moment.", JsonNode.Parse(data)!["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("", null, "scope.preset")]
    [InlineData(Url, "outline", "mode")]
    public async Task Houses_are_asked_only_where_there_are_some_and_only_in_the_chat(string url, string? mode, string field)
    {
        using var f = new AssistFactory { HousesUrl = url, Cloud = false };
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", Question(mode));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.NotNull(JsonNode.Parse(await r.Content.ReadAsStringAsync())!["errors"]![field]);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(Url, true)]
    public async Task Info_and_the_starters_say_whether_there_are_houses(string url, bool expected)
    {
        using var f = new AssistFactory { HousesUrl = url, Cloud = false };
        using HttpClient c = f.SignedIn();

        Assert.Equal(expected, JsonNode.Parse(await c.GetStringAsync("/v1/info"))!["houses"]!.GetValue<bool>());
        JsonArray verticals = JsonNode.Parse(await c.GetStringAsync("/v1/verticals"))!.AsArray();
        Assert.Equal(expected, verticals.Any(v => v!["preset"]!.GetValue<string>() == "houses"));
    }

    [Fact]
    public async Task A_cloud_model_hears_nothing_of_guests()
    {
        using var f = new AssistFactory { HousesUrl = Url, Cloud = true };
        using HttpClient c = f.SignedIn();
        using HttpResponseMessage r = await c.PostAsJsonAsync("/v1/chat", Question());

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(f.Model.Seen);
        Assert.Empty(f.Query.Domains);
        Assert.False(JsonNode.Parse(await c.GetStringAsync("/v1/info"))!["houses"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("openai", "https://models.internal/v1", false, true)]
    [InlineData("openai", "https://models.internal/v1", null, false)]
    [InlineData("openai", "https://models.internal/v1", true, false)]
    [InlineData("openai", null, false, false)]
    [InlineData("anthropic", null, null, false)]
    [InlineData("anthropic", "https://proxy.internal", false, false)]
    public void Only_a_model_of_the_installation_may_see_people(string provider, string? url, bool? cloud, bool may) =>
        Assert.Equal(may, new LlmOptions { Provider = provider, BaseUrl = url is null ? null : new Uri(url), Cloud = cloud, Model = "m" }.MaySeePeople);

    [Fact]
    public void The_days_that_words_mean_include_the_last_one()
    {
        string p = Prompt.Build(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), null, 6, new PromptContext(Vertical: Verticals.Houses));

        Assert.Contains("Today is 2026-12-03 (Thursday).", p, StringComparison.Ordinal);
        Assert.Contains("Next week: 2026-12-07 to 2026-12-13.", p, StringComparison.Ordinal);
        Assert.Contains("Last month: 2026-11-01 to 2026-11-30.", p, StringComparison.Ordinal);
    }

    [Fact]
    public void The_houses_have_their_own_address_and_every_step_reads_as_words()
    {
        var o = new QueryOptions { HousesMcpUrl = new Uri(Url) };
        Assert.Equal(Url, o.EndpointFor("houses").AbsoluteUri);
        Assert.Equal("Reading the calendar", StepFunction.Describe("houses_calendar", new Dictionary<string, object?>()));
        Assert.Equal("Checking what needs you", StepFunction.Describe("needs_me", new Dictionary<string, object?>()));
    }
}
