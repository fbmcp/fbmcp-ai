// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fbmcp.Houses.Api;

/// <summary>fbmcp-crud answered with an error. The message is written for the model and the user.</summary>
internal sealed class CrudApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// The read-only part of fbmcp-crud's real-estate API (<c>/api/v1</c>, its <c>docs/api/real-estate.openapi.json</c>).
/// Every call carries a token of the caller exchanged for <c>fbmcp-crud</c>, so the API shows only the caller's own
/// houses: another user's house is 404. Answers stay JSON: their shape belongs to fbmcp-crud.
/// </summary>
internal sealed class CrudClient(HttpClient http)
{
    public const string HttpClientName = "fbmcp-crud";

    public Task<JsonNode> HousesAsync(bool archived, CancellationToken ct) =>
        GetAsync(Url("/api/v1/houses", ("archived", archived ? "true" : null)), ct);

    public Task<JsonNode> HouseAsync(Guid id, CancellationToken ct) => GetAsync($"/api/v1/houses/{id}", ct);

    public Task<JsonNode> HouseSummaryAsync(Guid id, CancellationToken ct) => GetAsync($"/api/v1/houses/{id}/summary", ct);

    public Task<JsonNode> PortfolioSummaryAsync(string? currency, CancellationToken ct) =>
        GetAsync(Url("/api/v1/summary", ("currency", string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant())), ct);

    /// <summary>One page of a house's bookings, the latest first: <c>items</c>, and in <c>total</c> how many there are.</summary>
    public Task<JsonNode> BookingsAsync(Guid houseId, DateOnly? from, DateOnly? to, int page, CancellationToken ct) =>
        GetAsync(Url($"/api/v1/houses/{houseId}/bookings", ("from", Day(from)), ("to", Day(to)), ("page", Page(page))), ct);

    public Task<JsonNode> TenanciesAsync(Guid houseId, CancellationToken ct) =>
        GetAsync($"/api/v1/houses/{houseId}/tenancies", ct);

    public Task<JsonNode> PlatformsAsync(Guid houseId, CancellationToken ct) =>
        GetAsync($"/api/v1/houses/{houseId}/channel", ct);

    /// <param name="to">Not included.</param>
    public Task<JsonNode> CalendarAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        GetAsync(Url("/api/v1/calendar", ("from", Day(from)), ("to", Day(to))), ct);

    /// <summary>One page of a house's tasks, the open ones first.</summary>
    public Task<JsonNode> MaintenanceAsync(Guid houseId, bool openOnly, int page, CancellationToken ct) =>
        GetAsync(Url($"/api/v1/houses/{houseId}/maintenance", ("open", openOnly ? "true" : null), ("page", Page(page))), ct);

    /// <summary>One page of a house's entries, the newest first.</summary>
    public Task<JsonNode> LedgerAsync(Guid houseId, DateOnly? from, DateOnly? to, int page, CancellationToken ct) =>
        GetAsync(Url($"/api/v1/houses/{houseId}/ledger", ("from", Day(from)), ("to", Day(to)), ("page", Page(page))), ct);

    /// <summary>What the owner wrote about a house for guests and tenants, all of it.</summary>
    public Task<JsonNode> FactsAsync(Guid houseId, CancellationToken ct) => GetAsync($"/api/v1/houses/{houseId}/facts", ct);

    private static string? Page(int page) => page == 1 ? null : page.ToString(CultureInfo.InvariantCulture);

    /// <summary>The tenancies of all active houses, with their rents.</summary>
    public Task<JsonNode> AllTenanciesAsync(CancellationToken ct) => GetAsync("/api/v1/tenancies", ct);

    /// <summary>The open tasks of all active houses.</summary>
    public Task<JsonNode> AllMaintenanceAsync(CancellationToken ct) => GetAsync("/api/v1/maintenance", ct);

    /// <param name="to">Not included.</param>
    public Task<JsonNode> AllLedgerAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        GetAsync(Url("/api/v1/ledger", ("from", Day(from)), ("to", Day(to))), ct);

    /// <param name="to">Not included.</param>
    public Task<JsonNode> MoneyAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        GetAsync(Url("/api/v1/money", ("from", Day(from)), ("to", Day(to))), ct);

    /// <summary>Every guest and tenant with their stay. The API takes no name, so none is ever in an address or a log.</summary>
    public Task<JsonNode> PeopleAsync(CancellationToken ct) => GetAsync("/api/v1/people", ct);

    /// <summary>One page of the guests' reviews, the newest first. Reviews are long, so a page has 20.</summary>
    public Task<JsonNode> ReviewsAsync(Guid? houseId, string? topic, bool? good, bool urgent, bool replyReady, int page, CancellationToken ct) =>
        GetAsync(Url("/api/v1/reviews", ("houseId", houseId?.ToString()), ("topic", string.IsNullOrWhiteSpace(topic) ? null : topic.Trim()),
            ("good", good is { } g ? (g ? "true" : "false") : null), ("urgent", urgent ? "true" : null), ("replyReady", replyReady ? "true" : null),
            ("page", Page(page)), ("pageSize", "20")), ct);

    public Task<JsonNode> ReviewSummaryAsync(Guid? houseId, CancellationToken ct) =>
        GetAsync(Url("/api/v1/reviews/summary", ("houseId", houseId?.ToString())), ct);

    private async Task<JsonNode> GetAsync(string relativeUrl, CancellationToken ct)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri(relativeUrl, UriKind.Relative), ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new CrudApiException(response.StatusCode, Describe(response.StatusCode, body));
        }
        try
        {
            return JsonNode.Parse(body) ?? throw new CrudApiException(response.StatusCode, "fbmcp-crud answered with an empty body.");
        }
        catch (JsonException)
        {
            throw new CrudApiException(response.StatusCode, "fbmcp-crud answered with something that is not JSON.");
        }
    }

    private static string Describe(HttpStatusCode status, string body) => status switch
    {
        HttpStatusCode.NotFound => "Not found. The house does not exist or is not yours; call list_houses for your houses' ids.",
        HttpStatusCode.Unauthorized => "fbmcp-crud did not accept the sign-in. Sign in again.",
        HttpStatusCode.Forbidden => "fbmcp-crud refused: your account may not read houses.",
        HttpStatusCode.BadRequest => "fbmcp-crud refused the request: " + Detail(body),
        _ => $"fbmcp-crud answered {(int)status}.",
    };

    private static string Detail(string body)
    {
        try
        {
            if (JsonNode.Parse(body) is JsonObject o)
            {
                // The fields that are wrong say more than the title.
                if (o["errors"] is JsonObject { Count: > 0 } errors)
                {
                    return string.Join(" ", errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value?.AsArray().Select(m => m?.ToString()) ?? [])}"));
                }
                return (o["detail"] ?? o["title"])?.GetValue<string>() ?? "no details.";
            }
        }
        catch (JsonException)
        {
        }
        return "no details.";
    }

    private static string? Day(DateOnly? d) => d?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Url(string path, params (string Name, string? Value)[] query)
    {
        var s = new StringBuilder(path);
        char sep = '?';
        foreach ((string name, string? value) in query)
        {
            if (value is null)
            {
                continue;
            }
            s.Append(sep).Append(name).Append('=').Append(Uri.EscapeDataString(value));
            sep = '&';
        }
        return s.ToString();
    }
}
