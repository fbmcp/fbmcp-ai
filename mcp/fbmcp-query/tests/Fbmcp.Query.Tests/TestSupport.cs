// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using Microsoft.Extensions.Options;
using System.Text;

namespace Fbmcp.Query.Tests;

/// <summary>A clock stopped at one instant.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>An HTTP handler that records requests and answers from a function.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        (HttpStatusCode status, string body) = answer(request);
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

/// <summary>Portal links over a workflow list of their own, so a tool's recorded requests are only the tool's.</summary>
internal static class Portal
{
    public static readonly PortalLinks Off = new(Options.Create(new McpOptions()), Api(_ => throw new InvalidOperationException("No portal, no call."), null));

    /// <summary>Links to http://portal:4200 where each id is a plain events workflow: a workspace of its own.</summary>
    public static PortalLinks Of(params string[] ids) => With(string.Join(',', ids.Select(id => Workflow(id))));

    /// <summary>Links to http://portal:4200 over these workflows (JSON objects joined by commas).</summary>
    public static PortalLinks With(string workflows, string? domain = null) => Over(_ => (HttpStatusCode.OK,
        $$"""{"items":[{{workflows}}],"page":1,"pageSize":500,"total":{{JsonNode.Parse($"[{workflows}]")!.AsArray().Count}}}"""), domain);

    public static PortalLinks Over(Func<HttpRequestMessage, (HttpStatusCode, string)> answer, string? domain = null) =>
        new(Options.Create(new McpOptions { PortalUrl = new Uri("http://portal:4200") }), Api(answer, domain));

    public static string Workflow(string id, string dataset = "null", string preset = "monitoring") =>
        $$"""{"id":"{{id}}","latestRevision":1,"updatedAt":"2026-12-01T00:00:00Z","preset":"{{preset}}","dataset":{{dataset}}}""";

    private static OperatorClient Api(Func<HttpRequestMessage, (HttpStatusCode, string)> answer, string? domain) =>
        new(new HttpClient(new FakeHandler(answer)) { BaseAddress = new Uri("http://fbmcp-c:5080") }, new DomainScope(domain));
}
