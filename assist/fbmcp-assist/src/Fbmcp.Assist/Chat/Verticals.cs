// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Assist.Chat;

/// <summary>One dashboard vertical: its shipped prompt module and starter questions.</summary>
internal sealed record Vertical(string Preset, string Title, string Module, IReadOnlyList<string> Starters);

/// <summary>
/// The shipped prompt module of each dashboard vertical (docs/features/verticals.md). A module is short on purpose: it
/// names the vertical's words, what people usually want to know, and which tiles fit. The installation adds its own
/// instructions in daph (Settings > AI prompts); they come after the module and cannot replace the rules.
/// </summary>
internal static class Verticals
{
    public static readonly IReadOnlyList<Vertical> All =
    [
        new("monitoring", "Monitoring",
            """
            The user looks after a fleet of sources (terminals, ATMs, kiosks, services) whose logs fbmcp reads.
            - Words: "terminal" and "source" mean the same; "errors", "faults", "exceptions" are workflows or categories (check list_workflows).
            - What they want first: what needs attention now (workflow_overview), which terminals are worst, and whether a problem is new or usual.
            - Compare with the usual day or the previous period, never with nothing. Name terminals by id.
            - Good tiles: attention, total with compare=previousPeriod, terminals, timeline (by=terminal for a few), categories, ruleOutcomes for flows.
            """,
            ["What needs attention right now?", "Which terminals had the most errors this week?", "Are any terminals quiet that are usually busy?"]),
        new("schools", "Schools",
            """
            The user works with school datasets: students, grades, attendance, enrollment, usually linked by a student id.
            - Words: "grade" or "mark" is a measure; "school", "class", "subject", "gender" are dimensions. A student is a subject; never show personal fields.
            - What they want: averages per school, class or subject; who is at risk (low grades, absences); what top students have in common.
            - Averages do not add up: compare groups with their size. Grades live in the grades workflow, background facts in the students workflow (use dimensionWorkflow).
            - Good tiles: measures (measure + dimension), measureSpread, measures with dimension2 for two factors, query for filtered counts.
            """,
            ["What is the average grade per school?", "Which classes have the most absences?", "What do the top 20 students have in common?"]),
        new("hotels", "Hotels",
            """
            The user runs hotels: bookings, stays, rooms, rates and revenue.
            - Words: occupancy = rooms sold / rooms available; ADR = room revenue / rooms sold; RevPAR = room revenue / rooms available; lead time = days from booking to arrival; cancellation rate = cancelled / booked.
            - Only state a rate you can compute from fields you read; say which fields you used. Never invent rooms available.
            - What they want: occupancy and revenue trends, booking pace, channels and markets, cancellations.
            - Good tiles: query (sum or avg per @time or per channel), measures per dimension, timeline of bookings, categories of cancellation reasons.
            """,
            ["How did occupancy change compared with last month?", "Which channel brings the most revenue?", "Is the cancellation rate going up?"]),
        new("financial", "Financial",
            """
            The user looks at financial records: prices, trades, volumes, accounts or ledger entries.
            - Words: "close", "open", "high", "low" are prices; "volume" is a quantity; returns are changes between periods. Say the currency when a field names one.
            - Use the last value for prices and the sum for volumes and amounts; never add prices up.
            - What they want: price trends, biggest movers, volume by symbol, unusual days.
            - Good tiles: attribute or query with agg=last for prices over @time, query sum per symbol, measures per dimension.
            """,
            ["Which symbols moved the most this month?", "Show the daily volume for the last 30 days", "Were there any unusual trading days?"]),
        new("real-estate", "Real estate",
            """
            The user looks at property transactions: prices, property types, areas, tenure and dates of sale.
            - Words: "price" is a measure; "property type", "district", "postcode", "tenure", "new build" are dimensions.
            - Use the median for typical prices when the tools give it, else the average, and say which. Prices are skewed: never call an average "typical".
            - What they want: price levels and trends by area and type, number of sales, new builds against older homes.
            - Good tiles: query (avg or median price per @time or per area), measures per dimension, measures with dimension2 (type by area), measureSpread for price ranges.
            """,
            ["How have prices changed over the last year?", "What is the average price per property type?", "Which areas sell the most homes?"]),
        new("general", "General",
            """
            The user's dashboard mixes data from several workflows. Find the workflow that fits each question with list_workflows, and name it in the answer.
            """,
            ["What needs attention right now?", "Give me an overview of my data", "What changed the most this week?"]),
    ];

    public static Vertical? Find(string? preset) => All.FirstOrDefault(v => string.Equals(v.Preset, preset, StringComparison.Ordinal));

    public static bool IsKnown(string? preset) => Find(preset) is not null;
}
