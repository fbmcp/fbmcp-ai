// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Query.Tests;

public class TimeRangeTests
{
    // Wednesday 3 December 2026, 14:30 UTC.
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    [Fact]
    public void Default_is_the_last_7_utc_calendar_days_including_today()
    {
        TimeRange r = TimeRange.Resolve(null, null, null, Clock);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero), r.From);
        Assert.Equal(Clock.GetUtcNow(), r.To);
        Assert.Contains("last 7 days", r.Label, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("last_week")]
    [InlineData("LAST_7D")]
    [InlineData(" last_7d ")]
    public void Last_week_means_last_7d(string range)
    {
        TimeRange r = TimeRange.Resolve(range, null, null, Clock);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero), r.From);
    }

    [Fact]
    public void Last_1d_is_today()
    {
        TimeRange r = TimeRange.Resolve("last_1d", null, null, Clock);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero), r.From);
    }

    [Fact]
    public void Hours_are_rolling()
    {
        TimeRange r = TimeRange.Resolve("last_24h", null, null, Clock);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 14, 30, 0, TimeSpan.Zero), r.From);
        Assert.Equal(Clock.GetUtcNow(), r.To);
    }

    [Fact]
    public void Yesterday_is_one_whole_utc_day()
    {
        TimeRange r = TimeRange.Resolve("yesterday", null, null, Clock);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero), r.From);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero), r.To);
    }

    [Fact]
    public void Dates_alone_cover_whole_days_and_win_over_range()
    {
        TimeRange r = TimeRange.Resolve("last_24h", "2026-11-01", "2026-11-30", Clock);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), r.From);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), r.To);
    }

    [Fact]
    public void Times_with_offsets_become_utc()
    {
        TimeRange r = TimeRange.Resolve(null, "2026-12-01T10:00:00+02:00", "2026-12-01T12:00:00Z", Clock);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), r.From);
    }

    [Fact]
    public void From_alone_ends_now_and_to_alone_starts_7_days_before()
    {
        Assert.Equal(Clock.GetUtcNow(), TimeRange.Resolve(null, "2026-12-01", null, Clock).To);
        TimeRange onlyTo = TimeRange.Resolve(null, null, "2026-12-01", Clock);
        Assert.Equal(onlyTo.To.AddDays(-7), onlyTo.From);
    }

    [Theory]
    [InlineData("last_month", null, null)]
    [InlineData("last_0d", null, null)]
    [InlineData("last_400d", null, null)]
    [InlineData(null, "2026-12-02", "2026-12-01")]
    [InlineData(null, "yesterday-ish", null)]
    [InlineData(null, "2024-01-01", "2026-01-01")]
    public void Bad_ranges_explain_themselves(string? range, string? from, string? to)
    {
        ArgumentException e = Assert.Throws<ArgumentException>(() => TimeRange.Resolve(range, from, to, Clock));
        Assert.False(string.IsNullOrWhiteSpace(e.Message));
    }
}
