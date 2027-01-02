// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json.Nodes;
using Fbmcp.Auth.Identity;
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
    /// <param name="deployed">The addresses in the service's own settings. Any other one never leads into this installation.</param>
    /// <param name="transport">For tests: the HTTP client calls go through. The caller owns it.</param>
    public static IChatClient Create(LlmOptions o, IReadOnlyCollection<Uri> deployed, HttpClient? transport = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (o.Model.Length == 0)
        {
            throw new InvalidOperationException("Llm:Model is required (the model name the server knows).");
        }

        HttpClient? owned = transport is null ? OwnConnections(deployed) : null;
        HttpClient http = transport ?? owned!;
        try
        {
            // A server may need no key, but the client library does.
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
            JsonObject fields = ExtraFields.Read(o.Options, out string? wrong) ?? throw new InvalidOperationException($"Llm:Options has to be {wrong}.");
            if (fields.Count > 0)
            {
                options.AddPolicy(new ExtraFields(fields), PipelinePosition.PerCall);
            }
            var client = new OpenAIClient(new ApiKeyCredential(o.ApiKey.Length > 0 ? o.ApiKey : "none"), options);
            IChatClient inner = client.GetChatClient(o.Model).AsIChatClient();
            return owned is null ? inner : new OwnedConnections(inner, owned);
        }
        catch
        {
            owned?.Dispose();
            throw;
        }
    }

    /// <summary>A connection pool for one model client only. The SDK keeps its own timeouts.</summary>
    private static HttpClient OwnConnections(IReadOnlyCollection<Uri> deployed) =>
        new(OutsideServers.Handler(deployed)) { Timeout = Timeout.InfiniteTimeSpan };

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
