// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Llm;

/// <summary>
/// Asks Claude to keep what the calls of one answer, and of the next questions, have in common. Reading it back costs a
/// tenth of its price or less, and writing it a quarter more once. The kept text ends at two marks: after the part of the
/// instructions that is the same for everyone (with the tools, which come before it), and after the last message, which
/// the next round of tool calls reads again. A prompt without <see cref="StableLength"/> is used once and gets no marks.
/// </summary>
internal sealed class PromptCacheClient(IChatClient inner) : DelegatingChatClient(inner)
{
    /// <summary>On the system message: how many of its first characters do not depend on the user, the day or the page.</summary>
    public const string StableLength = "fbmcp.stable-length";

    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(Marked(messages), options, cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(Marked(messages), options, cancellationToken);

    /// <summary>
    /// The messages with the marks, on copies: the caller sends the same messages again in the next round, and marks that
    /// stayed on them would add up to more than Claude accepts.
    /// </summary>
    internal static List<ChatMessage> Marked(IEnumerable<ChatMessage> messages)
    {
        List<ChatMessage> all = [.. messages];
        if (all.Count < 2 || all[0].Role != ChatRole.System
            || all[0].AdditionalProperties?.TryGetValue(StableLength, out object? value) != true || value is not int stable)
        {
            return all;
        }
        string text = all[0].Text;
        List<AIContent> system = [new TextContent(text[..stable]).WithCacheControl(new Anthropic.Models.Messages.CacheControlEphemeral())];
        if (stable < text.Length) system.Add(new TextContent(text[stable..]));
        all[0] = new ChatMessage(ChatRole.System, system);

        ChatMessage last = all[^1];
        AIContent? end = last.Contents.LastOrDefault() switch
        {
            TextContent t when t.Text.Length > 0 => new TextContent(t.Text),
            FunctionResultContent r => new FunctionResultContent(r.CallId, r.Result) { Exception = r.Exception },
            _ => null,
        };
        if (end is not null)
        {
            all[^1] = new ChatMessage(last.Role, [.. last.Contents.SkipLast(1), end.WithCacheControl(new Anthropic.Models.Messages.CacheControlEphemeral())]);
        }
        return all;
    }
}
