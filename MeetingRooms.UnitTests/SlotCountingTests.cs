using System.Globalization;
using FluentAssertions;
using MeetingRooms.Domain.Availability;

namespace MeetingRooms.UnitTests;

// FindGaps, EnumerateSlots and CountSlots must agree with FindSlots, which the scenarios in FreeSlotFinderTests pin down.
public sealed class SlotCountingTests
{
    private static readonly DateOnly Day = new(2031, 3, 10);
    private static readonly DateTimeOffset LongAgo = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, string, string, int, string[]> Scenarios => new()
    {
        // window from, window to, now, duration (minutes), blocking intervals as "start-end"
        { "09:00", "15:00", "00:00", 60, ["10:00-11:00", "12:00-13:30"] },
        { "09:00", "11:00", "00:00", 60, [] },
        { "09:07", "11:00", "00:00", 60, [] },
        { "09:00", "12:30", "00:00", 60, ["09:00-10:50"] },
        { "09:00", "12:00", "10:05", 60, [] },
        { "09:00", "13:00", "00:00", 30, ["11:30-12:00", "10:30-11:30", "10:00-11:00", "10:15-10:45"] },
        { "09:00", "12:00", "00:00", 60, ["08:00-09:30", "11:30-14:00", "06:00-07:00"] },
        { "09:00", "15:00", "00:00", 120, ["10:00-11:00", "12:00-13:30"] },
        { "00:00", "23:45", "00:00", 15, ["01:10-01:20", "05:00-05:01"] },
        { "09:00", "12:00", "00:00", 1440, [] }
    };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EnumerateAndCount_AgreeWithFindSlots(string from, string to, string now, int minutes, string[] blocking)
    {
        var duration = TimeSpan.FromMinutes(minutes);
        var intervals = blocking.Select(b => b.Split('-')).Select(p => new TimeInterval(At(p[0]), At(p[1]))).ToList();
        var nowValue = now == "00:00" ? LongAgo : At(now);

        var expected = FreeSlotFinder.FindSlots(At(from), At(to), nowValue, duration, intervals);
        var gaps = FreeSlotFinder.FindGaps(At(from), At(to), nowValue, intervals);

        FreeSlotFinder.EnumerateSlots(gaps, duration).Should().Equal(expected);
        FreeSlotFinder.CountSlots(gaps, duration).Should().Be(expected.Count);
    }

    [Fact]
    public void FindGaps_ReturnsTheMergedFreeParts()
    {
        var gaps = FreeSlotFinder.FindGaps(At("09:00"), At("15:00"), LongAgo,
            [Interval("12:00", "13:30"), Interval("10:00", "11:00"), Interval("10:30", "10:45")]);

        gaps.Should().Equal(Interval("09:00", "10:00"), Interval("11:00", "12:00"), Interval("13:30", "15:00"));
    }

    [Theory]
    [InlineData("09:00", "10:00", 60, 1)]   // the gap is exactly as long as the meeting
    [InlineData("09:00", "09:45", 60, 0)]   // too short
    [InlineData("09:05", "10:15", 60, 1)]   // off the grid: only 09:15 fits
    [InlineData("09:05", "10:14", 60, 0)]   // off the grid and one minute too short
    [InlineData("09:00", "11:00", 15, 8)]
    public void CountSlots_CountsQuarterStartsThatFit(string start, string end, int minutes, int expected)
    {
        FreeSlotFinder.CountSlots([Interval(start, end)], TimeSpan.FromMinutes(minutes)).Should().Be(expected);
    }

    [Fact]
    public void CountSlots_OverThirtyDays_MatchesEnumeration()
    {
        var gaps = new[] { new TimeInterval(At("00:00"), At("00:00").AddDays(30)) };
        var duration = TimeSpan.FromHours(1);

        FreeSlotFinder.CountSlots(gaps, duration).Should().Be(30 * 96 - 3).And.Be(FreeSlotFinder.EnumerateSlots(gaps, duration).Count());
    }

    [Fact]
    public void CountAndEnumerate_RejectAnInvalidDuration()
    {
        var count = () => FreeSlotFinder.CountSlots([], TimeSpan.FromMinutes(10));
        var enumerate = () => FreeSlotFinder.EnumerateSlots([], TimeSpan.FromMinutes(10));

        count.Should().Throw<ArgumentException>().WithParameterName("duration");
        enumerate.Should().Throw<ArgumentException>().WithParameterName("duration");
    }

    private static DateTimeOffset At(string time) =>
        new(Day.ToDateTime(TimeOnly.Parse(time, CultureInfo.InvariantCulture)), TimeSpan.Zero);

    private static TimeInterval Interval(string start, string end) => new(At(start), At(end));
}
