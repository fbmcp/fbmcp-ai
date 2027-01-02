// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using Fbmcp.Admin.Api;
using Fbmcp.Admin.Tools;

namespace Fbmcp.Admin.Tests;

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

internal static class Fake
{
    public static (OperatorClient, FakeHandler) Operator(Func<HttpRequestMessage, (HttpStatusCode, string)> answer)
    {
        var h = new FakeHandler(answer);
        return (new OperatorClient(new HttpClient(h) { BaseAddress = new Uri("http://fbmcp-c:5080") }), h);
    }

    public static (AssistClient, FakeHandler) Assist(Func<HttpRequestMessage, (HttpStatusCode, string)> answer, bool configured = true)
    {
        var h = new FakeHandler(answer);
        return (new AssistClient(new HttpClient(h) { BaseAddress = configured ? new Uri("http://fbmcp-assist:5100") : null }), h);
    }

    /// <summary>The tools with an installation that has reviews and no messages.</summary>
    public static (GuestAiTools, FakeHandler) Guests(Func<HttpRequestMessage, (HttpStatusCode, string)> answer)
    {
        var h = new FakeHandler(answer);
        return (new GuestAiTools(new ReviewAiClient(new HttpClient(h) { BaseAddress = new Uri("http://houses:5130") }), new MessageAiClient(new HttpClient(h))), h);
    }
}
