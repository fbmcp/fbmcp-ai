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
/// Read-only tools over the signed-in user's own houses in fbmcp-crud: the houses, their bookings, tenants,
/// platforms, maintenance and money. Nothing here changes anything; another user's house is "not found".
/// </summary>
[McpServerToolType]
internal sealed class HouseTools(CrudClient api)
{
    private const string HouseIdHelp = "The house's id (a UUID) from list_houses.";
    private const string AnyHouseHelp = "The house's id (a UUID) from list_houses. Empty: all active houses, each row with its 'house' and 'currency'.";
    private const string FromHelp = "First day, yyyy-MM-dd (included). Empty: no lower bound.";
    private const string ToHelp = "Last day, yyyy-MM-dd (included). Empty: no upper bound.";
    private const string RoiHelp =
        "'roi' is income less costs over the purchase price for the last 12 full months, without the mortgage, which it gives " +
        "apart; with costs of 0 call it the return before costs. It is optional: when it is absent, do not ask the user for the details. ";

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
        "(ledger), occupancy and open maintenance, as fbmcp-crud computes them. " + RoiHelp +
        "Money is only of the houses in 'currency'; " +
        "'currencies' lists the others: ask once for each, and never add them up. Each house also says how many guests wait for an " +
        "answer ('requests'), how many bookings are double booked ('doubleBookings') and whether the platforms need the owner " +
        "('channelProblem'): name these first. Quote its numbers; do not recompute them.")]
    public Task<JsonNode> PortfolioSummary(
        [Description("Three capitals, such as AED. Empty: the currency most of the houses are in.")] string? currency = null,
        CancellationToken ct = default) =>
        Run(() => api.PortfolioSummaryAsync(currency, ct));

    [McpServerTool(Name = "needs_me", Title = "What needs me", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("All that waits for the user in all houses, the most pressing first: guests who wait for an answer, double " +
        "bookings, platforms with a problem, late rents and overdue tasks. 'count' is how many there are and 'counts' how many of " +
        "each. Use it alone for what needs the user or is urgent. A 'count' of 0 means that nothing does.")]
    public Task<JsonNode> NeedsMe(CancellationToken ct = default) =>
        Run(async () =>
        {
            Task<JsonNode> summary = api.PortfolioSummaryAsync(null, ct);
            Task<JsonNode> tenancies = api.AllTenanciesAsync(ct);
            Task<JsonNode> tasks = api.AllMaintenanceAsync(ct);
            await Task.WhenAll(summary, tenancies, tasks).ConfigureAwait(false);
            return Needs(await summary.ConfigureAwait(false), await tenancies.ConfigureAwait(false), await tasks.ConfigureAwait(false));
        });

    [McpServerTool(Name = "house_summary", Title = "One house in numbers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("fbmcp-crud's summary of one house: revenue, costs, occupancy, maintenance and, when known, its market " +
        "value context from the sales data. " + RoiHelp + "Quote its numbers; do not recompute them.")]
    public Task<JsonNode> HouseSummary([Description(HouseIdHelp)] string houseId, CancellationToken ct = default) =>
        Run(() => api.HouseSummaryAsync(Id(houseId), ct));

    [McpServerTool(Name = "list_bookings", Title = "A house's bookings", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The bookings of one house (guest stays with their dates, status and price), optionally within days. " +
        "'source' is the platform a booking came from; absent, it was entered by hand. 'doubleBooked' means that another booking " +
        "or a tenant holds one of its nights too. Tenants are not here: use list_tenancies. For all houses at once use houses_calendar.")]
    public Task<JsonNode> ListBookings(
        [Description(HouseIdHelp)] string houseId,
        [Description(FromHelp)] string? from = null,
        [Description(ToHelp)] string? to = null,
        CancellationToken ct = default) =>
        Run(() => api.BookingsAsync(Id(houseId), Day(from, "from"), Day(to, "to"), ct));

    [McpServerTool(Name = "list_tenancies", Title = "Tenants and rents", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The tenants of all houses, or of one, the latest first: who rents, since when and until when (no 'endsOn': no end " +
        "is agreed), the monthly rent and the deposit. 'lateRents' are the rents that should have been paid by now and were not " +
        "(empty: all are paid), 'nextRent' is the one still to come and 'paidUpTo' the last month up to which every rent is paid: use " +
        "these for which rents are unpaid. For one house, 'rents' has every month, with 'paidOn' (absent: not paid) and 'overdue'.")]
    public Task<JsonNode> ListTenancies([Description(AnyHouseHelp)] string? houseId = null, CancellationToken ct = default) =>
        Run(async () => Blank(houseId)
            ? await Named(await api.AllTenanciesAsync(ct).ConfigureAwait(false), OnlyUnpaid, ct).ConfigureAwait(false)
            : await Named(await api.TenanciesAsync(Id(houseId!), ct).ConfigureAwait(false), Unpaid, ct, archived: true).ConfigureAwait(false));

    [McpServerTool(Name = "platform_status", Title = "A house on Airbnb and Booking.com", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("How one house stands on Airbnb and Booking.com: whether it is on them ('state': absent means never), the linked " +
        "accounts and what each needs, the details still missing, the last error, and the guests who wait for an answer " +
        "('requests', with 'answerBy' and, in 'clash', why it cannot be accepted). 'available' false: this installation does not " +
        "sell on platforms. It cannot answer a guest: the user does that in the Platforms tab of the house.")]
    public Task<JsonNode> PlatformStatus([Description(HouseIdHelp)] string houseId, CancellationToken ct = default) =>
        Run(() => api.PlatformsAsync(Id(houseId), ct));

    [McpServerTool(Name = "houses_calendar", Title = "Who is in my houses", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Who holds the nights of all the user's active houses between two days: bookings and tenants together, with double " +
        "bookings marked. Use it for questions across houses, such as which house is free next week. A stay's 'to' is the day it " +
        "ends, which is free again. Cancelled bookings are left out.")]
    public Task<JsonNode> HousesCalendar(
        [Description("First day, yyyy-MM-dd (included).")] string from,
        [Description("Last day, yyyy-MM-dd (included). At most 100 days in all.")] string to,
        CancellationToken ct = default) =>
        // The API leaves its last day out; the tools include it, as everywhere here.
        Run(() => api.CalendarAsync(Needed(from, "from"), Needed(to, "to").AddDays(1), ct));

    [McpServerTool(Name = "list_maintenance", Title = "Maintenance", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The maintenance tasks (one-off and recurring, with when they are due and whether they are 'overdue'): the open ones " +
        "of all houses, the first due first, or those of one house.")]
    public Task<JsonNode> ListMaintenance(
        [Description(AnyHouseHelp)] string? houseId = null,
        [Description("For one house: only tasks still open (default false: all). For all houses it is always only the open ones.")] bool openOnly = false,
        CancellationToken ct = default) =>
        Run(async () => Blank(houseId)
            ? await Named(await api.AllMaintenanceAsync(ct).ConfigureAwait(false), null, ct).ConfigureAwait(false)
            : await Named(await api.MaintenanceAsync(Id(houseId!), openOnly, ct).ConfigureAwait(false), null, ct, archived: true).ConfigureAwait(false));

    [McpServerTool(Name = "houses_money", Title = "Money of a period", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What came in and went out of all the user's houses between two days: for each currency the income, the costs and " +
        "what is left ('net'), per month, per house, and what they are made of (an income part without 'category' is bookings). " +
        "Use it for how much was earned or spent. Quote its numbers, do not recompute them, and never add up two currencies.")]
    public Task<JsonNode> HousesMoney(
        [Description("First day, yyyy-MM-dd (included).")] string from,
        [Description("Last day, yyyy-MM-dd (included). At most 366 days in all.")] string to,
        CancellationToken ct = default) =>
        Run(() => api.MoneyAsync(Needed(from, "from"), Needed(to, "to").AddDays(1), ct));

    [McpServerTool(Name = "find_person", Title = "Find a guest or tenant", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds guests and tenants by name in all houses: the house and the days of each stay, the latest first (at most 20). " +
        "'to' is the day they leave; absent, no end is agreed.")]
    public Task<JsonNode> FindPerson(
        [Description("The name or a part of it, at least 2 letters. Accents and capitals do not matter.")] string name,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            string wanted = (name ?? "").Trim();
            if (wanted.Length < 2)
            {
                throw new ArgumentException("'name' must have at least 2 letters.");
            }
            JsonNode people = await api.PeopleAsync(ct).ConfigureAwait(false);
            var found = new JsonArray([.. people.AsArray().Where(p => Matches(p?["name"]?.GetValue<string>(), wanted)).Take(MostPeople).Select(p => p!.DeepClone())]);
            return await Named(found, null, ct).ConfigureAwait(false);
        });

    [McpServerTool(Name = "list_ledger", Title = "Income and cost entries", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The single income and cost entries, with their day, category and amount, of one house or of all. Bookings are not " +
        "in it: for totals use houses_money.")]
    public Task<JsonNode> ListLedger(
        [Description(AnyHouseHelp)] string? houseId = null,
        [Description(FromHelp + " All houses need both days, at most 366 apart.")] string? from = null,
        [Description(ToHelp)] string? to = null,
        CancellationToken ct = default) =>
        Run(async () => Blank(houseId)
            ? await Named(await api.AllLedgerAsync(Needed(from, "from"), Needed(to, "to").AddDays(1), ct).ConfigureAwait(false), null, ct).ConfigureAwait(false)
            : await Named(await api.LedgerAsync(Id(houseId!), Day(from, "from"), Day(to, "to"), ct).ConfigureAwait(false), null, ct, archived: true).ConfigureAwait(false));

    private const int MostPeople = 20;

    /// <summary>The same things, in the same order, as "Needs you" on daph's Home.</summary>
    private static JsonObject Needs(JsonNode summary, JsonNode tenancies, JsonNode tasks)
    {
        List<JsonNode> houses = [.. summary["houses"]!.AsArray().Where(h => !Is(h, "archived")).Select(h => h!)];
        Dictionary<string, JsonNode> byId = houses.ToDictionary(h => h["id"]!.GetValue<string>(), h => h, StringComparer.OrdinalIgnoreCase);
        var needs = new JsonArray();
        var counts = new JsonObject();

        void Add(string what, IEnumerable<JsonObject> found)
        {
            int n = 0;
            foreach (JsonObject one in found)
            {
                one.Insert(0, "what", what);
                needs.Add(one);
                n++;
            }
            if (n > 0)
            {
                counts[what] = n;
            }
        }
        JsonNode? Of(JsonNode? row, string field) =>
            row?["houseId"]?.GetValue<string>() is { } id && byId.TryGetValue(id, out JsonNode? h) ? h[field]?.DeepClone() : null;

        Add("guests wait for an answer", houses.Where(h => Number(h, "requests") > 0)
            .Select(h => new JsonObject { ["house"] = h["name"]?.DeepClone(), ["guests"] = Number(h, "requests") }));
        Add("double booked", houses.Where(h => Number(h, "doubleBookings") > 0)
            .Select(h => new JsonObject { ["house"] = h["name"]?.DeepClone() }));
        Add("Airbnb or Booking.com has a problem", houses.Where(h => Is(h, "channelProblem"))
            .Select(h => new JsonObject { ["house"] = h["name"]?.DeepClone() }));
        Add("late rent", tenancies.AsArray()
            .SelectMany(t => (t?["rents"]?.AsArray() ?? []).Where(r => Is(r, "overdue")).Select(r => new JsonObject
            {
                ["house"] = Of(t, "name"),
                ["tenant"] = t!["tenantName"]?.DeepClone(),
                ["dueOn"] = r!["dueOn"]?.DeepClone(),
                ["amount"] = r["amount"]?.DeepClone(),
                ["currency"] = Of(t, "currency"),
            })));
        Add("overdue task", tasks.AsArray().Where(t => Is(t, "overdue")).Select(t => new JsonObject
        {
            ["house"] = Of(t, "name"),
            ["task"] = t!["title"]?.DeepClone(),
            ["dueOn"] = t["dueDate"]?.DeepClone(),
        }));
        return new JsonObject { ["asOf"] = summary["asOf"]?.DeepClone(), ["count"] = needs.Count, ["counts"] = counts, ["needs"] = needs };
    }

    private static bool Is(JsonNode? row, string field) => row?[field]?.GetValue<bool>() == true;

    private static int Number(JsonNode row, string field) => row[field]?.GetValue<int>() ?? 0;

    /// <summary>
    /// The rows, each with its house's name and currency, so nobody has to match ids or guess the currency. When a row
    /// was saved says nothing to a reader and is left out.
    /// </summary>
    private async Task<JsonNode> Named(JsonNode rows, Action<JsonObject>? also, CancellationToken ct, bool archived = false)
    {
        JsonArray list = rows.AsArray();
        if (list.Count == 0)
        {
            return rows;
        }
        Dictionary<string, JsonNode> houses = (await api.HousesAsync(archived, ct).ConfigureAwait(false)).AsArray()
            .ToDictionary(h => h!["id"]!.GetValue<string>(), h => h!, StringComparer.OrdinalIgnoreCase);
        foreach (JsonObject row in list.OfType<JsonObject>())
        {
            if (row["houseId"]?.GetValue<string>() is { } id && houses.TryGetValue(id, out JsonNode? house))
            {
                row["house"] = house["name"]?.DeepClone();
                row["currency"] = house["currency"]?.DeepClone();
            }
            row.Remove("createdAt");
            row.Remove("updatedAt");
            also?.Invoke(row);
        }
        return rows;
    }

    /// <summary>As <see cref="Unpaid"/>, without the list of every month, so an answer for all houses stays short.</summary>
    private static void OnlyUnpaid(JsonObject tenancy)
    {
        Unpaid(tenancy);
        tenancy.Remove("rents");
    }

    /// <summary>Says which of a tenancy's rents are late, which comes next and up to which month all are paid.</summary>
    private static void Unpaid(JsonObject tenancy)
    {
        List<JsonNode> rents = [.. (tenancy["rents"]?.AsArray() ?? []).Where(r => r is not null).Select(r => r!)];
        List<JsonNode> unpaid = [.. rents.Where(r => r["paidOn"] is null)];
        static JsonObject Due(JsonNode r) => new() { ["dueOn"] = r["dueOn"]?.DeepClone(), ["amount"] = r["amount"]?.DeepClone() };
        static bool Late(JsonNode r) => r["overdue"]?.GetValue<bool>() == true;
        tenancy["lateRents"] = new JsonArray([.. unpaid.Where(Late).Select(Due)]);
        if (unpaid.FirstOrDefault(r => !Late(r)) is { } next)
        {
            tenancy["nextRent"] = Due(next);
        }
        // The month in words: a small model gets it wrong when it has to work it out from the days.
        if (rents.TakeWhile(r => r["paidOn"] is not null).LastOrDefault()?["dueOn"]?.GetValue<string>() is { } last
            && DateOnly.TryParseExact(last, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly month))
        {
            tenancy["paidUpTo"] = month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        }
    }

    private static bool Matches(string? name, string wanted) =>
        name is not null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, wanted, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static bool Blank(string? houseId) => string.IsNullOrWhiteSpace(houseId);

    private static Guid Id(string houseId) =>
        Guid.TryParse(houseId?.Trim(), out Guid id) ? id : throw new ArgumentException("'houseId' must be a house id (a UUID) from list_houses.");

    private static DateOnly Needed(string? s, string name) =>
        Day(s, name) is { } d && d < DateOnly.MaxValue ? d : throw new ArgumentException($"'{name}' must be a day as yyyy-MM-dd.");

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
