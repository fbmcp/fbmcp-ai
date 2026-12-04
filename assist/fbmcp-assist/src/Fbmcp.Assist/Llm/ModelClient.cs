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
    /// <param name="o">The settings.</param>
    /// <param name="transport">For tests: the HTTP client OpenAI-compatible calls go through.</param>
    public static IChatClient Create(LlmOptions o, HttpClient? transport = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (o.IsAnthropic)
        {
            AnthropicClient anthropic = o.ApiKey.Length > 0 ? new AnthropicClient { ApiKey = o.ApiKey } : new AnthropicClient();
            return anthropic.AsIChatClient(o.ResolvedModel, o.MaxOutputTokens);
        }
        if (!string.Equals(o.Provider, "openai", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Llm:Provider '{o.Provider}' is not known. Use openai or anthropic.");
        }
        if (o.ResolvedModel.Length == 0)
        {
            throw new InvalidOperationException("Llm:Model is required for the openai provider (the model name the server knows).");
        }
        // Local servers ignore the key, but the client library needs one.
        // The user agent names this service, as OpenCode asks of its clients.
        var options = new OpenAIClientOptions { Endpoint = o.BaseUrl, NetworkTimeout = o.Timeout, UserAgentApplicationId = "fbmcp-assist" };
        if (transport is not null)
        {
            options.Transport = new HttpClientPipelineTransport(transport);
        }
        if (ModelSession.Wanted(o.BaseUrl))
        {
            options.AddPolicy(new OpenCodeSessionPolicy(), PipelinePosition.PerCall);
        }
        var client = new OpenAIClient(new ApiKeyCredential(o.ApiKey.Length > 0 ? o.ApiKey : "none"), options);
        return client.GetChatClient(o.ResolvedModel).AsIChatClient();
    }
}
