// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fbmcp.Admin.Api;

/// <summary>A service answered with an error. The message is written for the model and the user.</summary>
internal sealed class ApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>An RFC 9457 problem, as fbmcp-c and fbmcp-assist answer refused calls.</summary>
internal sealed record ProblemDto(string? Title, string? Detail, Dictionary<string, string[]>? Errors);

/// <summary>
/// Calls one JSON API with the caller's exchanged token (<see cref="Auth.ExchangedTokenHandler"/>), so the service
/// checks the caller's own roles. Answers pass through as JSON: the service's own DTOs are the contract.
/// </summary>
internal abstract class JsonApi(HttpClient http, string service)
{
    /// <summary>The service's name in messages, for example "fbmcp-c".</summary>
    protected string Service { get; } = service;

    protected Task<JsonNode?> SendAsync(
        HttpMethod method, string relativeUrl, JsonNode? body, CancellationToken ct,
        Action<HttpRequestHeaders>? headers = null) =>
        SendContentAsync(method, relativeUrl,
            body is null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct, headers);

    /// <summary>Sends any body (for example a multipart form) and reads the JSON answer. Disposes <paramref name="content"/>.</summary>
    protected async Task<JsonNode?> SendContentAsync(
        HttpMethod method, string relativeUrl, HttpContent? content, CancellationToken ct,
        Action<HttpRequestHeaders>? headers = null)
    {
        if (http.BaseAddress is null)
        {
            content?.Dispose();
            throw new ApiException(HttpStatusCode.ServiceUnavailable, $"{Service} is not configured on this server.");
        }
        using var request = new HttpRequestMessage(method, new Uri(relativeUrl, UriKind.Relative)) { Content = content };
        headers?.Invoke(request.Headers);
        using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(response.StatusCode, Describe(response.StatusCode, text));
        }
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    /// <summary>What went wrong, in words, with the service's own reason when it gave one.</summary>
    protected virtual string Describe(HttpStatusCode status, string body)
    {
        string what = status switch
        {
            HttpStatusCode.Unauthorized => $"{Service} did not accept the sign-in",
            HttpStatusCode.Forbidden => $"the signed-in user lacks the permission {Service} needs for this (call whoami to see the roles)",
            HttpStatusCode.NotFound => $"{Service} has no such item",
            HttpStatusCode.BadRequest => $"{Service} refused the change",
            HttpStatusCode.Conflict => $"{Service} refused the change because it conflicts with what is there",
            HttpStatusCode.PreconditionFailed => "someone saved a newer revision since it was read: read it again, apply the change to it, and save with its eTag",
            HttpStatusCode.PaymentRequired => $"{Service}'s license is not usable",
            HttpStatusCode.RequestEntityTooLarge => $"{Service} refused the input as too large",
            HttpStatusCode.TooManyRequests => $"{Service} refused it: too many in the last minute, wait and try again",
            HttpStatusCode.ServiceUnavailable => $"{Service} is not ready",
            _ => $"{Service} answered with an error",
        };
        string detail = ProblemText(body);
        return detail.Length > 0 ? $"{what} ({(int)status}): {detail}" : $"{what} ({(int)status}).";
    }

    private static string ProblemText(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "";
        }
        try
        {
            ProblemDto? p = JsonSerializer.Deserialize(body, AdminJsonContext.Default.ProblemDto);
            if (p is null)
            {
                return "";
            }
            var sb = new StringBuilder(p.Detail ?? p.Title ?? "");
            foreach ((string field, string[] messages) in p.Errors ?? [])
            {
                sb.Append(sb.Length > 0 ? "; " : "").Append(field).Append(": ").Append(string.Join(", ", messages));
            }
            return sb.ToString();
        }
        catch (JsonException)
        {
            return "";
        }
    }

    protected static string Path(string value) => Uri.EscapeDataString(value);
}
