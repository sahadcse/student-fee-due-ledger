using FluentAssertions;
using Ledger.Domain.Services;

namespace Ledger.UnitTests;

public class DhakaTimeTests
{
    [Fact]
    public void Day_range_for_2026_12_12()
    {
        var (start, end) = DhakaTime.GetUtcDayRange(new DateOnly(2026, 12, 12));

        start.Should().Be(new DateTimeOffset(2026, 12, 11, 18, 0, 0, TimeSpan.Zero));
        end.Should().Be(new DateTimeOffset(2026, 12, 12, 18, 0, 0, TimeSpan.Zero));
        start.Offset.Should().Be(TimeSpan.Zero);
        end.Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Boundary_23_59_59_belongs_to_the_day_and_midnight_to_the_next()
    {
        var day = new DateOnly(2026, 12, 12);
        var (start, end) = DhakaTime.GetUtcDayRange(day);

        var lastSecond = new DateTimeOffset(2026, 12, 12, 23, 59, 59, TimeSpan.FromHours(6));
        var nextMidnight = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.FromHours(6));
        var firstSecond = new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.FromHours(6));

        (firstSecond >= start && firstSecond < end).Should().BeTrue();
        (lastSecond >= start && lastSecond < end).Should().BeTrue();
        (nextMidnight >= start && nextMidnight < end).Should().BeFalse();
        nextMidnight.Should().Be(end);
    }

    [Fact]
    public void UTC_instant_converts_to_next_dhaka_date()
    {
        // 18:00Z on Dec 11 is exactly midnight Dec 12 in Dhaka, regardless of server zone.
        var utc = new DateTimeOffset(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);
        DhakaTime.ToDhakaDate(utc).Should().Be(new DateOnly(2026, 12, 12));
        DhakaTime.ToDhakaDate(utc.AddSeconds(-1)).Should().Be(new DateOnly(2026, 12, 11));
    }

    [Fact]
    public void Iso_string_has_plus_0600()
    {
        var utc = new DateTimeOffset(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);
        DhakaTime.ToDhakaIsoString(utc).Should().Be("2026-12-12T00:00:00+06:00");
    }

    [Fact]
    public void Month_and_year_boundaries()
    {
        var (start, end) = DhakaTime.GetUtcDayRange(new DateOnly(2026, 12, 31));
        start.Should().Be(new DateTimeOffset(2026, 12, 30, 18, 0, 0, TimeSpan.Zero));
        end.Should().Be(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero));
    }
}
