// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Fbmcp.Assist.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly SavedInMemory saved = new();
    private readonly AssistFactory f;

    public SettingsTests() => f = new AssistFactory { Saved = saved };

    public void Dispose() => f.Dispose();

    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private static readonly object OpenCode = new
    {
        provider = "openai",
        baseUrl = "https://opencode.ai/inference/openai/v1",
        model = "glm-flash",
        cloud = true,
        apiKey = "oc_sk_test_1234abcd",
    };

    [Fact]
    public async Task Only_admins_see_or_change_the_model()
    {
        using HttpClient viewer = f.SignedIn("fbmcp-assist", "viewer");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/v1/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync("/v1/settings", OpenCode)).StatusCode);
        Assert.Null(saved.Text);
    }

    [Fact]
    public async Task Before_a_change_the_configured_model_is_used()
    {
        using HttpClient admin = f.Admin();
        JsonNode s = await Json(await admin.GetAsync("/v1/settings"));
        Assert.Equal("test-model", s["model"]!.GetValue<string>());
        Assert.Equal("http://llm.test/v1", s["baseUrl"]!.GetValue<string>());
        Assert.False(s["apiKeySet"]!.GetValue<bool>());
        Assert.False(s["saved"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_change_is_saved_used_at_once_and_never_shows_the_key()
    {
        using HttpClient admin = f.Admin();
        using HttpResponseMessage put = await admin.PutAsJsonAsync("/v1/settings", OpenCode);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        string body = await put.Content.ReadAsStringAsync();
        Assert.DoesNotContain("oc_sk_test", body, StringComparison.Ordinal);
        Assert.Equal("…abcd", JsonNode.Parse(body)!["apiKeyHint"]!.GetValue<string>());

        JsonNode info = await Json(await admin.GetAsync("/v1/info"));
        Assert.Equal("glm-flash", info["model"]!.GetValue<string>());
        Assert.True(info["cloud"]!.GetValue<bool>());
        Assert.Equal("opencode.ai", info["host"]!.GetValue<string>());
        Assert.Contains("oc_sk_test_1234abcd", saved.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(f.SettingsFile));

        // A restart reads the saved change.
        using var again = new AssistFactory { Saved = saved };
        using HttpClient admin2 = again.Admin();
        JsonNode s = await Json(await admin2.GetAsync("/v1/settings"));
        Assert.Equal("glm-flash", s["model"]!.GetValue<string>());
        Assert.True(s["saved"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_wrong_change_is_refused_with_the_fields_to_fix()
    {
        using HttpClient admin = f.Admin();
        using HttpResponseMessage r = await admin.PutAsJsonAsync("/v1/settings", new { provider = "gemini", baseUrl = "ftp://x", model = "" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        JsonNode errors = (await Json(r))["errors"]!;
        Assert.NotNull(errors["provider"]);
        Assert.NotNull(errors["baseUrl"]);
        Assert.Null(saved.Text);
    }

    [Fact]
    public async Task Only_listed_model_hosts_are_accepted()
    {
        using HttpClient admin = f.Admin();
        // An internal service: an admin could otherwise point the assistant (and its key) at it.
        using HttpResponseMessage r = await admin.PutAsJsonAsync("/v1/settings", new { baseUrl = "http://fbmcp-c:5080/v1" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("fbmcp-c", (await Json(r))["errors"]!["baseUrl"]![0]!.GetValue<string>());
        Assert.Null(saved.Text);

        using HttpResponseMessage known = await admin.PutAsJsonAsync("/v1/settings", new { baseUrl = "https://api.openai.com/v1" });
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
    }

    [Fact]
    public async Task The_saved_key_is_not_sent_to_a_new_address()
    {
        using HttpClient admin = f.Admin();
        (await admin.PutAsJsonAsync("/v1/settings", OpenCode)).EnsureSuccessStatusCode();

        using HttpResponseMessage moved = await admin.PutAsJsonAsync("/v1/settings", new { baseUrl = "https://elsewhere.example/v1" });
        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
        Assert.NotNull((await Json(moved))["errors"]!["apiKey"]);

        // Same address, other model: the key stays.
        using HttpResponseMessage same = await admin.PutAsJsonAsync("/v1/settings", new { model = "big" });
        Assert.True((await Json(same))["apiKeySet"]!.GetValue<bool>());

        // An empty key removes it.
        using HttpResponseMessage removed = await admin.PutAsJsonAsync("/v1/settings", new { apiKey = "" });
        Assert.False((await Json(removed))["apiKeySet"]!.GetValue<bool>());
    }

    private static StringContent Question() => new(
        """{"messages":[{"role":"user","content":"errors per terminal?"}]}""", System.Text.Encoding.UTF8, "application/json");

    [Fact]
    public async Task AI_mode_is_off_until_a_model_is_set_up()
    {
        using var bare = new AssistFactory { Configured = false };
        using HttpClient admin = bare.Admin();
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
        Assert.False((await Json(await admin.GetAsync("/v1/settings")))["enabled"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/v1/chat", Question())).StatusCode);

        // A model and its key switch it on.
        using HttpResponseMessage on = await admin.PutAsJsonAsync("/v1/settings", OpenCode);
        Assert.True((await Json(on))["enabled"]!.GetValue<bool>());
        Assert.True((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_cloud_address_without_a_key_does_not_switch_it_on()
    {
        using var bare = new AssistFactory { Configured = false };
        using HttpClient admin = bare.Admin();
        using HttpResponseMessage r = await admin.PutAsJsonAsync("/v1/settings", new { provider = "openai", model = "gpt" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.NotNull((await Json(r))["errors"]!["apiKey"]);
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Only_admins_switch_AI_mode_off()
    {
        using HttpClient viewer = f.SignedIn("fbmcp-assist", "viewer");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync("/v1/settings")).StatusCode);
        Assert.True((await Json(await viewer.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Switching_off_wipes_the_key_stops_answers_and_stays_off_after_a_restart()
    {
        using HttpClient admin = f.Admin();
        (await admin.PutAsJsonAsync("/v1/settings", OpenCode)).EnsureSuccessStatusCode();
        CancellationToken running = f.Services.GetRequiredService<Fbmcp.Assist.Llm.ModelSettings>().AnswersToken;

        using HttpResponseMessage off = await admin.DeleteAsync("/v1/settings");
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        JsonNode s = await Json(off);
        Assert.False(s["enabled"]!.GetValue<bool>());
        Assert.False(s["apiKeySet"]!.GetValue<bool>());
        Assert.Null(s["baseUrl"]);
        Assert.True(running.IsCancellationRequested);
        Assert.DoesNotContain("oc_sk_test", saved.Text, StringComparison.Ordinal);
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/v1/chat", Question())).StatusCode);

        // A restart stays off, although the deployment's own settings name a model.
        using var again = new AssistFactory { Saved = saved };
        using HttpClient admin2 = again.Admin();
        Assert.False((await Json(await admin2.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());

        // Switching on needs the key again: nothing of the old settings is left to fall back on.
        using HttpResponseMessage noKey = await admin2.PutAsJsonAsync("/v1/settings", new { provider = "openai", model = "glm-flash" });
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        using HttpResponseMessage on = await admin2.PutAsJsonAsync("/v1/settings", OpenCode);
        Assert.True((await Json(on))["enabled"]!.GetValue<bool>());
    }

    private static readonly string Before = System.Text.Json.JsonSerializer.Serialize(new
    {
        provider = "openai",
        baseUrl = "https://opencode.ai/v1",
        model = "old-model",
        apiKey = "old-old-old-old-key",
        cloud = true,
        enabled = true,
    });

    [Fact]
    public async Task Settings_of_a_file_move_to_the_key_service_and_the_file_goes_away()
    {
        await File.WriteAllTextAsync(f.SettingsFile, Before);
        using HttpClient admin = f.Admin();
        JsonNode s = await Json(await admin.GetAsync("/v1/settings"));
        Assert.Equal(("old-model", "…-key"), (s["model"]!.GetValue<string>(), s["apiKeyHint"]!.GetValue<string>()));
        Assert.Contains("old-old-old-old-key", saved.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(f.SettingsFile));

        // One that comes back from an old backup changes nothing, and goes away too.
        (await admin.PutAsJsonAsync("/v1/settings", OpenCode)).EnsureSuccessStatusCode();
        using var again = new AssistFactory { Saved = saved };
        await File.WriteAllTextAsync(again.SettingsFile, Before);
        using HttpClient admin2 = again.Admin();
        Assert.Equal("glm-flash", (await Json(await admin2.GetAsync("/v1/settings")))["model"]!.GetValue<string>());
        Assert.False(File.Exists(again.SettingsFile));
    }

    [Fact]
    public async Task Without_the_key_service_AI_mode_stays_off_and_nothing_gets_lost()
    {
        await File.WriteAllTextAsync(f.SettingsFile, Before);
        saved.Up = false;
        using HttpClient admin = f.Admin();
        // Not the deployment's own model: an admin may have switched it off.
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
        Assert.True(File.Exists(f.SettingsFile));
        using HttpResponseMessage noKey = await admin.PutAsJsonAsync("/v1/settings", new { model = "other" });
        Assert.NotNull((await Json(noKey))["errors"]!["apiKey"]);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.PutAsJsonAsync("/v1/settings", OpenCode)).StatusCode);
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());

        saved.Up = true;
        await f.Services.GetRequiredService<Fbmcp.Assist.Llm.ModelSettings>().LoadAsync(CancellationToken.None);
        Assert.Equal("old-model", (await Json(await admin.GetAsync("/v1/settings")))["model"]!.GetValue<string>());

        // Off is off at once, and the admin is told that the key is still there.
        saved.Up = false;
        using HttpResponseMessage off = await admin.DeleteAsync("/v1/settings");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, off.StatusCode);
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
        saved.Up = true;
        (await admin.DeleteAsync("/v1/settings")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("oc_sk", saved.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Damaged_settings_switch_it_off()
    {
        saved.Text = "{\"apiKey\": oc_sk";
        using HttpClient admin = f.Admin();
        Assert.False((await Json(await admin.GetAsync("/v1/info")))["enabled"]!.GetValue<bool>());
    }

    /// <summary>The only test that uses the real place, which all copies share.</summary>
    [Fact]
    public async Task The_key_service_keeps_them()
    {
        IEnumerable<KeyValuePair<string, string?>> keys = Fbmcp.Auth.Database.Tests.TestKeys.Settings("assist");
        using (var one = new AssistFactory { Saved = null, Keys = keys })
        using (HttpClient admin = one.Admin())
        {
            (await admin.PutAsJsonAsync("/v1/settings", OpenCode)).EnsureSuccessStatusCode();
        }
        using var two = new AssistFactory { Saved = null, Keys = keys };
        using HttpClient admin2 = two.Admin();
        Assert.Equal("…abcd", (await Json(await admin2.GetAsync("/v1/settings")))["apiKeyHint"]!.GetValue<string>());
        (await admin2.DeleteAsync("/v1/settings")).EnsureSuccessStatusCode();
        using var three = new AssistFactory { Saved = null, Keys = keys };
        using HttpClient admin3 = three.Admin();
        Assert.False((await Json(await admin3.GetAsync("/v1/settings")))["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Models_lists_the_servers_models_that_can_call_tools()
    {
        using HttpClient admin = f.Admin();
        using HttpResponseMessage r = await admin.PostAsJsonAsync("/v1/settings/models", OpenCode);
        JsonNode list = await Json(r);
        Assert.Equal(["big", "glm-flash"], list["models"]!.AsArray().Select(m => m!.GetValue<string>()));
        HttpRequestMessage sent = Assert.Single(f.ModelServer.Requests);
        Assert.Equal("https://opencode.ai/inference/openai/v1/models", sent.RequestUri!.ToString());
        Assert.Equal("oc_sk_test_1234abcd", sent.Headers.Authorization!.Parameter);
    }
}

public class OpenCodeSessionTests
{
    private const string Reply = """{"id":"x","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"OK"},"finish_reason":"stop"}]}""";

    private static async Task<HttpRequestMessage> Call(string baseUrl, string? conversation)
    {
        var handler = new FakeHandler((_, _) => (HttpStatusCode.OK, Reply));
        using var http = new HttpClient(handler);
        Microsoft.Extensions.AI.IChatClient model = Fbmcp.Assist.Llm.ModelClient.Create(
            new LlmOptions { Provider = "openai", BaseUrl = new Uri(baseUrl), Model = "m", ApiKey = "k" }, http);
        using (conversation is null ? null : Fbmcp.Assist.Llm.ModelSession.Use(conversation))
        {
            await model.GetResponseAsync([new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, "hi")]);
        }
        return Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OpenCode_gets_the_conversation_as_its_session_and_our_name_as_user_agent()
    {
        HttpRequestMessage r = await Call("https://opencode.ai/inference/go/openai/v1", "fbmcp-assist-c1");
        Assert.Equal("fbmcp-assist-c1", Assert.Single(r.Headers.GetValues("x-opencode-session")));
        Assert.StartsWith("fbmcp-assist", r.Headers.UserAgent.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_servers_get_no_session_header()
    {
        HttpRequestMessage r = await Call("http://localhost:8081/v1", "fbmcp-assist-c1");
        Assert.False(r.Headers.Contains("x-opencode-session"));
    }
}
