// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using Fbmcp.Assist.Chat;
using Fbmcp.Assist.Llm;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Tests;

/// <summary>What Claude is sent, read from the request the SDK makes.</summary>
public class PromptCacheTests
{
    private const string Reply = """{"id":"m","type":"message","role":"assistant","model":"claude-test","content":[{"type":"text","text":"OK"}],"stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":10,"cache_creation_input_tokens":20,"cache_read_input_tokens":300,"output_tokens":5}}""";

    private static readonly AITool Tool = AIFunctionFactory.Create((string by) => by, "count_matches", "Counts.");

    private static async Task<(JsonNode Body, ChatResponse Answer)> Send(IEnumerable<ChatMessage> messages, ChatOptions options)
    {
        var handler = new FakeHandler((_, _) => (HttpStatusCode.OK, Reply));
        using var http = new HttpClient(handler);
        using IChatClient model = ModelClient.Create(new LlmOptions { Provider = "anthropic", Model = "claude-test", ApiKey = "k" }, http);
        ChatResponse answer = await model.GetResponseAsync(messages, options);
        return (JsonNode.Parse(handler.Bodies.Single())!, answer);
    }

    private static int Marks(JsonNode body) => body.ToJsonString().Split("\"cache_control\":{").Length - 1;

    private static ChatMessage System(string prompt) =>
        new(ChatRole.System, prompt) { AdditionalProperties = new() { [PromptCacheClient.StableLength] = Prompt.StableLength(prompt) } };

    [Fact]
    public async Task The_shared_instructions_and_the_last_message_are_kept()
    {
        string prompt = Prompt.Build(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), null, 4, new PromptContext());
        List<ChatMessage> messages = [System(prompt), new(ChatRole.User, "How many?"),
            new(ChatRole.Assistant, [new FunctionCallContent("c1", "count_matches", new Dictionary<string, object?> { ["by"] = "terminal" })]),
            new(ChatRole.Tool, [new FunctionResultContent("c1", "164")])];

        for (int round = 0; round < 3; round++) // The same messages are sent again: the marks must not add up.
        {
            (JsonNode body, _) = await Send(messages, new ChatOptions { Tools = [Tool] });
            JsonArray system = body["system"]!.AsArray();
            Assert.Equal(2, system.Count);
            Assert.NotNull(system[0]!["cache_control"]);
            Assert.Null(system[1]!["cache_control"]);
            Assert.DoesNotContain("2026-12-03", (string)system[0]!["text"]!, StringComparison.Ordinal);
            Assert.Equal(prompt, (string)system[0]!["text"]! + (string)system[1]!["text"]!);
            JsonNode last = body["messages"]!.AsArray()[^1]!["content"]!.AsArray()[^1]!;
            Assert.Equal("tool_result", (string)last["type"]!);
            Assert.NotNull(last["cache_control"]);
            Assert.Equal(2, Marks(body));
        }
    }

    [Fact]
    public async Task The_last_call_keeps_the_list_of_tools_but_may_not_use_them()
    {
        (JsonNode body, _) = await Send([System("Rules.\n# Today\nIt is today."), new(ChatRole.User, "Hi")], new ChatOptions { Tools = [Tool], ToolMode = ChatToolMode.None });
        Assert.Single(body["tools"]!.AsArray());
        Assert.Equal("none", (string)body["tool_choice"]!["type"]!);
    }

    [Fact]
    public async Task Kept_tokens_are_counted_too()
    {
        (_, ChatResponse answer) = await Send([System("Rules.\n# Today\nIt is today."), new(ChatRole.User, "Hi")], new ChatOptions());
        Assert.Equal((330, 5), (answer.Usage!.InputTokenCount, answer.Usage.OutputTokenCount));
    }

    [Fact]
    public async Task A_streamed_answer_counts_its_tokens_once()
    {
        const string Events = """
            event: message_start
            data: {"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"claude-test","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":10,"cache_creation_input_tokens":20,"cache_read_input_tokens":300,"output_tokens":1}}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"OK"}}

            event: content_block_stop
            data: {"type":"content_block_stop","index":0}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"input_tokens":10,"cache_creation_input_tokens":20,"cache_read_input_tokens":300,"output_tokens":5}}

            event: message_stop
            data: {"type":"message_stop"}


            """;
        using var http = new HttpClient(new EventHandler(Events));
        using IChatClient model = ModelClient.Create(new LlmOptions { Provider = "anthropic", Model = "claude-test", ApiKey = "k" }, http);
        long input = 0, output = 0;
        await foreach (ChatResponseUpdate u in model.GetStreamingResponseAsync([System("Rules.\n# Today\nIt is today."), new(ChatRole.User, "Hi")]))
        {
            foreach (UsageContent c in u.Contents.OfType<UsageContent>())
            {
                input += c.Details.InputTokenCount ?? 0;
                output += c.Details.OutputTokenCount ?? 0;
            }
        }
        Assert.Equal((330, 5), (input, output));
    }

    private sealed class EventHandler(string events) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events, global::System.Text.Encoding.UTF8, "text/event-stream") });
    }

    [Fact]
    public async Task A_prompt_that_is_used_once_is_not_kept()
    {
        (JsonNode body, _) = await Send([new(ChatRole.System, "Write a summary."), new(ChatRole.User, "Hi")], new ChatOptions());
        Assert.Equal(0, Marks(body));
    }

    [Fact]
    public void The_shared_part_ends_before_the_day_and_the_page()
    {
        var scope = new ScopeContext(Workspace: "My flats");
        foreach (Vertical? v in Verticals.All.Append(Verticals.Houses).Append(null))
        {
            string a = Prompt.Build(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), null, 4, new PromptContext(Vertical: v));
            string b = Prompt.Build(new DateTimeOffset(2027, 1, 9, 10, 0, 0, TimeSpan.Zero), new DashboardContext("Mine", []), 4, new PromptContext(Vertical: v, Scope: scope));
            Assert.Equal(a[..Prompt.StableLength(a)], b[..Prompt.StableLength(b)]);
            Assert.True(Prompt.StableLength(a) > a.Length / 2);
        }
    }
}
