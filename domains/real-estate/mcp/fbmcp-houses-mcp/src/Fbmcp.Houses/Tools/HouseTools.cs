// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Fbmcp.Auth;
using Fbmcp.Houses.Api;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Fbmcp.Houses.Tools;

/// <summary>
/// Read-only tools over the signed-in user's own houses in fbmcp-crud: the houses, their bookings, maintenance and
/// money. Nothing here changes anything; another user's house is "not found".
/// </summary>
[McpServerToolType]
internal sealed class HouseTools(CrudClient api)
{
    private const string HouseIdHelp = "The house's id (a UUID) from list_houses.";
    private const string FromHelp = "First day, yyyy-MM-dd (included). Empty: no lower bound.";
    private const string ToHelp = "Last day, yyyy-MM-dd (included). Empty: no upper bound.";

    [McpServerTool(Name = "list_houses", Title = "List my houses", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the signed-in user's own houses (id, name, address, type, rooms and the other fields fbmcp-crud keeps). " +
        "Start here: the other tools take a house id from this list.")]
    public Task<JsonNode> ListHouses(
        [Description("Also list archived houses (default false).")] bool archived = false,
        CancellationToken ct = default) =>
        Run(() => api.HousesAsync(archived, ct));

    [McpServerTool(Name = "get_house", Title = "One house", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("One of the user's houses, with every field fbmcp-crud keeps for it.")]
    public Task<JsonNode> GetHouse([Description(HouseIdHelp)] string houseId, CancellationToken ct = default) =>
        Run(() => api.HouseAsync(Id(houseId), ct));

    [McpServerTool(Name = "portfolio_summary", Title = "All my houses in numbers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("fbmcp-crud's summary of all the user's houses: revenue (confirmed bookings and ledger income), costs " +
        "(ledger), occupancy and open maintenance, as fbmcp-crud computes them. Quote its numbers; do not recompute them.")]
    public Task<JsonNode> PortfolioSummary(CancellationToken ct = default) => Run(() => api.PortfolioSummaryAsync(ct));

    [McpServerTool(Name = "house_summary", Title = "One house in numbers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("fbmcp-crud's summary of one house: revenue, costs, occupancy, maintenance and, when known, its market " +
        "value context from the sales data. Quote its numbers; do not recompute them.")]
    public Task<JsonNode> HouseSummary([Description(HouseIdHelp)] string houseId, CancellationToken ct = default) =>
        Run(() => api.HouseSummaryAsync(Id(houseId), ct));

    [McpServerTool(Name = "list_bookings", Title = "A house's bookings", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The bookings of one house (guest stays with their dates, status and price), optionally within days.")]
    public Task<JsonNode> ListBookings(
        [Description(HouseIdHelp)] string houseId,
        [Description(FromHelp)] string? from = null,
        [Description(ToHelp)] string? to = null,
        CancellationToken ct = default) =>
        Run(() => api.BookingsAsync(Id(houseId), Day(from, "from"), Day(to, "to"), ct));

    [McpServerTool(Name = "list_maintenance", Title = "A house's maintenance", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The maintenance tasks of one house (one-off and recurring, with when they are due and whether they are done).")]
    public Task<JsonNode> ListMaintenance(
        [Description(HouseIdHelp)] string houseId,
        [Description("Only tasks still open (default false: all).")] bool openOnly = false,
        CancellationToken ct = default) =>
        Run(() => api.MaintenanceAsync(Id(houseId), openOnly, ct));

    [McpServerTool(Name = "list_ledger", Title = "A house's money", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The ledger of one house: income and cost entries with their day, category and amount, optionally within days.")]
    public Task<JsonNode> ListLedger(
        [Description(HouseIdHelp)] string houseId,
        [Description(FromHelp)] string? from = null,
        [Description(ToHelp)] string? to = null,
        CancellationToken ct = default) =>
        Run(() => api.LedgerAsync(Id(houseId), Day(from, "from"), Day(to, "to"), ct));

    private static Guid Id(string houseId) =>
        Guid.TryParse(houseId?.Trim(), out Guid id) ? id : throw new ArgumentException("'houseId' must be a house id (a UUID) from list_houses.");

    private static DateOnly? Day(string? s, string name)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }
        return DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d)
            ? d
            : throw new ArgumentException($"'{name}' must be a day as yyyy-MM-dd.");
    }

    /// <summary>Turns the errors a caller can fix into <see cref="McpException"/>, whose message the model sees.</summary>
    private static async Task<JsonNode> Run(Func<Task<JsonNode>> body)
    {
        try
        {
            return await body().ConfigureAwait(false);
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (CrudApiException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (AuthServiceException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (HttpRequestException e)
        {
            throw new McpException("fbmcp-crud or fbmcp-a could not be reached.", e);
        }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException)
        {
            throw new McpException("fbmcp-crud took too long to answer.", e);
        }
    }
}
