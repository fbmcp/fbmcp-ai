// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ClientModel;
using System.ClientModel.Primitives;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Fbmcp.Assist.Llm;

/// <summary>Makes the one model client of this service from <see cref="LlmOptions"/>. It holds no user state.</summary>
internal static class ModelClient
{
    /// <summary>
    /// A model client with its own connections. Disposing it closes them, so switching AI mode off (or to another model)
    /// leaves no open connection to the model's server.
    /// </summary>
    /// <param name="o">The settings.</param>
    /// <param name="transport">For tests: the HTTP client calls go through. The caller owns it.</param>
    public static IChatClient Create(LlmOptions o, HttpClient? transport = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (!o.IsAnthropic && !string.Equals(o.Provider, "openai", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Llm:Provider '{o.Provider}' is not known. Use openai or anthropic.");
        }
        if (!o.IsAnthropic && o.ResolvedModel.Length == 0)
        {
            throw new InvalidOperationException("Llm:Model is required for the openai provider (the model name the server knows).");
        }
        if (o.IsAnthropic && o.ApiKey.Length == 0 && o.IgnoreEnvironmentKey)
        {
            throw new InvalidOperationException("The Claude API needs an API key.");
        }

        HttpClient? owned = transport is null ? OwnConnections() : null;
        HttpClient http = transport ?? owned!;
        try
        {
            IChatClient inner;
            if (o.IsAnthropic)
            {
                AnthropicClient anthropic = o.ApiKey.Length > 0
                    ? new AnthropicClient { ApiKey = o.ApiKey, HttpClient = http }
                    : new AnthropicClient { HttpClient = http };
                inner = new PromptCacheClient(anthropic.AsIChatClient(o.ResolvedModel, o.MaxOutputTokens));
            }
            else
            {
                // Local servers ignore the key, but the client library needs one.
                // The user agent names this service, as OpenCode asks of its clients.
                var options = new OpenAIClientOptions
                {
                    Endpoint = o.BaseUrl,
                    NetworkTimeout = o.Timeout,
                    UserAgentApplicationId = "fbmcp-assist",
                    Transport = new HttpClientPipelineTransport(http),
                };
                if (ModelSession.Wanted(o.BaseUrl))
                {
                    options.AddPolicy(new OpenCodeSessionPolicy(), PipelinePosition.PerCall);
                }
                var client = new OpenAIClient(new ApiKeyCredential(o.ApiKey.Length > 0 ? o.ApiKey : "none"), options);
                inner = client.GetChatClient(o.ResolvedModel).AsIChatClient();
            }
            return owned is null ? inner : new OwnedConnections(inner, owned);
        }
        catch
        {
            owned?.Dispose();
            throw;
        }
    }

    /// <summary>A connection pool for one model client only. The SDKs keep their own timeouts.</summary>
    private static HttpClient OwnConnections() =>
        new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>A model client that closes its connections when disposed.</summary>
    private sealed class OwnedConnections(IChatClient inner, HttpClient http) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                http.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
