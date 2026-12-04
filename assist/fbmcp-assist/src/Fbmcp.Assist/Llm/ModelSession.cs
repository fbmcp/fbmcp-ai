// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ClientModel.Primitives;

namespace Fbmcp.Assist.Llm;

/// <summary>
/// The conversation the current model call belongs to. OpenCode routes and caches by it: it asks every client to send a
/// stable <c>x-opencode-session</c> per conversation, and OpenCode Go refuses chat calls without it.
/// </summary>
internal static class ModelSession
{
    private static readonly AsyncLocal<string?> Current = new();

    /// <summary>The id for calls made in this async flow, until the scope is disposed.</summary>
    public static IDisposable Use(string id)
    {
        string? before = Current.Value;
        Current.Value = id;
        return new Restore(before);
    }

    /// <summary>The current conversation's id, or a new one for a call outside a conversation.</summary>
    public static string Id => Current.Value ?? "fbmcp-assist-" + Guid.NewGuid().ToString("N");

    /// <summary>True for OpenCode's API (Zen and Go), which wants the session header.</summary>
    public static bool Wanted(Uri? baseUrl) =>
        baseUrl is not null && (baseUrl.Host == "opencode.ai" || baseUrl.Host.EndsWith(".opencode.ai", StringComparison.OrdinalIgnoreCase));

    private sealed class Restore(string? before) : IDisposable
    {
        public void Dispose() => Current.Value = before;
    }
}

/// <summary>Adds <c>x-opencode-session</c> to each model request.</summary>
internal sealed class OpenCodeSessionPolicy : PipelinePolicy
{
    public const string Header = "x-opencode-session";

    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.Request.Headers.Set(Header, ModelSession.Id);
        ProcessNext(message, pipeline, currentIndex);
    }

    public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.Request.Headers.Set(Header, ModelSession.Id);
        return ProcessNextAsync(message, pipeline, currentIndex);
    }
}
