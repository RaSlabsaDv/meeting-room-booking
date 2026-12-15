using System.Globalization;
using FluentAssertions;
using MeetingRooms.Domain.Availability;

namespace MeetingRooms.UnitTests;

public sealed class FreeSlotFinderTests
{
    private static readonly DateOnly Day = new(2031, 3, 10);
    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);

    // Far in the past, so `now` does not cut the window unless a test says so.
    private static readonly DateTimeOffset LongAgo = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AcceptanceExample_ReturnsEveryQuarterWhereTheMeetingFits()
    {
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("15:00"), LongAgo, OneHour,
            [Interval("10:00", "11:00"), Interval("12:00", "13:30")]);

        StartTimes(slots).Should().Equal("09:00", "11:00", "13:30", "13:45", "14:00");
        slots.Should().OnlyContain(s => s.Duration == OneHour);
        slots[^1].End.Should().Be(At("15:00"));
    }

    [Fact]
    public void NoBookings_ReturnsEveryQuarter_AndTheLastSlotEndsExactlyAtTheWindowEnd()
    {
        var slots = FreeSlotFinder.FindSlots(At("09:00"), At("11:00"), LongAgo, OneHour, []);

        StartTimes(slots).Should().Equal("09:00", "09:15", "09:30", "09:45", "10:00");
        slots[^1].End.Should().Be(At("11:00"));
    }

    [Fact]
    public void BookingAcrossMidnight_BlocksBothDays()
    {
        var nextDay = Day.AddDays(1);

        var slots = FreeSlotFinder.FindSlots(
            At("22:00"), At("02:00", nextDay), LongAgo, OneHour,
            [new TimeInterval(At("23:00"), At("01:00", nextDay))]);

        slots.Should().Equal(
            new TimeInterval(At("22:00"), At("23:00")),
            new TimeInterval(At("01:00", nextDay), At("02:00", nextDay)));
    }

    [Fact]
    public void OverlappingTouchingAndUnsortedIntervals_AreMerged()
    {
        // 10:00–11:30 overlap, 11:30–12:00 touches them, 10:15–10:45 lies inside: one busy block 10:00–12:00.
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("13:00"), LongAgo, TimeSpan.FromMinutes(30),
            [Interval("11:30", "12:00"), Interval("10:30", "11:30"), Interval("10:00", "11:00"), Interval("10:15", "10:45")]);

        StartTimes(slots).Should().Equal("09:00", "09:15", "09:30", "12:00", "12:15", "12:30");
    }

    [Fact]
    public void WindowStartOffTheGrid_FirstSlotIsTheNextQuarter()
    {
        var slots = FreeSlotFinder.FindSlots(At("09:07"), At("11:00"), LongAgo, OneHour, []);

        StartTimes(slots).Should().Equal("09:15", "09:30", "09:45", "10:00");
    }

    [Fact]
    public void GapStartOffTheGrid_FirstSlotIsTheNextQuarter()
    {
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("12:30"), LongAgo, OneHour, [Interval("09:00", "10:50")]);

        StartTimes(slots).Should().Equal("11:00", "11:15", "11:30");
    }

    [Fact]
    public void NowInsideTheWindow_NoSlotStartsBeforeTheNextQuarterAfterNow()
    {
        var slots = FreeSlotFinder.FindSlots(At("09:00"), At("12:00"), At("10:05"), OneHour, []);

        StartTimes(slots).Should().Equal("10:15", "10:30", "10:45", "11:00");
    }

    [Fact]
    public void NowExactlyOnAQuarter_ThatQuarterIsStillOffered()
    {
        var slots = FreeSlotFinder.FindSlots(At("09:00"), At("11:00"), At("10:00"), OneHour, []);

        StartTimes(slots).Should().Equal("10:00");
    }

    [Fact]
    public void NowAtOrAfterTheWindowEnd_ReturnsNothing()
    {
        FreeSlotFinder.FindSlots(At("09:00"), At("11:00"), At("11:00"), OneHour, []).Should().BeEmpty();
        FreeSlotFinder.FindSlots(At("09:00"), At("11:00"), At("13:00"), OneHour, []).Should().BeEmpty();
    }

    [Fact]
    public void DurationLongerThanEveryGap_ReturnsNothing()
    {
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("15:00"), LongAgo, TimeSpan.FromHours(2),
            [Interval("10:00", "11:00"), Interval("12:00", "13:30")]);

        slots.Should().BeEmpty();
    }

    [Fact]
    public void IntervalsReachingOutsideTheWindow_AreClipped()
    {
        // One starts before the window, one ends after it; one lies entirely outside and changes nothing.
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("12:00"), LongAgo, OneHour,
            [Interval("08:00", "09:30"), Interval("11:30", "14:00"), Interval("06:00", "07:00")]);

        StartTimes(slots).Should().Equal("09:30", "09:45", "10:00", "10:15", "10:30");
        slots[^1].End.Should().Be(At("11:30"));
    }

    [Fact]
    public void BackToBackWithBookings_IsAllowed()
    {
        var slots = FreeSlotFinder.FindSlots(
            At("09:00"), At("12:00"), LongAgo, OneHour, [Interval("09:00", "10:00"), Interval("11:00", "12:00")]);

        slots.Should().Equal(new TimeInterval(At("10:00"), At("11:00")));
    }

    [Fact]
    public void InputsWithOtherOffsets_AreComparedAndReturnedInUtc()
    {
        var plusTwo = TimeSpan.FromHours(2);

        // 11:00–17:00 at +02:00 is 09:00–15:00 UTC; the booking is 10:00–11:00 UTC.
        var slots = FreeSlotFinder.FindSlots(
            At("09:00").ToOffset(plusTwo), At("15:00").ToOffset(plusTwo), LongAgo, TimeSpan.FromHours(4),
            [new TimeInterval(At("10:00").ToOffset(plusTwo), At("11:00").ToOffset(plusTwo))]);

        slots.Should().Equal(new TimeInterval(At("11:00"), At("15:00")));
        slots[0].Start.Offset.Should().Be(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    [InlineData(10)]
    [InlineData(24 * 60 + 15)]
    public void InvalidDuration_Throws(int minutes)
    {
        var find = () => FreeSlotFinder.FindSlots(At("09:00"), At("10:00"), LongAgo, TimeSpan.FromMinutes(minutes), []);

        find.Should().Throw<ArgumentException>().WithParameterName("duration");
    }

    [Fact]
    public void LongestAllowedDuration_IsAccepted()
    {
        var slots = FreeSlotFinder.FindSlots(At("00:00"), At("00:00", Day.AddDays(1)), LongAgo, TimeSpan.FromHours(24), []);

        slots.Should().Equal(new TimeInterval(At("00:00"), At("00:00", Day.AddDays(1))));
    }

    [Fact]
    public void WindowThatDoesNotEndAfterItStarts_Throws()
    {
        var empty = () => FreeSlotFinder.FindSlots(At("10:00"), At("10:00"), LongAgo, OneHour, []);
        var reversed = () => FreeSlotFinder.FindSlots(At("11:00"), At("10:00"), LongAgo, OneHour, []);

        empty.Should().Throw<ArgumentException>().WithParameterName("to");
        reversed.Should().Throw<ArgumentException>().WithParameterName("to");
    }

    [Fact]
    public void BlockingIntervalThatDoesNotEndAfterItStarts_Throws()
    {
        var find = () => FreeSlotFinder.FindSlots(At("09:00"), At("12:00"), LongAgo, OneHour, [Interval("10:00", "10:00")]);

        find.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("2031-03-10T09:00:00Z", "2031-03-10T09:00:00Z")]
    [InlineData("2031-03-10T09:00:00.0000001Z", "2031-03-10T09:15:00Z")]
    [InlineData("2031-03-10T09:00:01Z", "2031-03-10T09:15:00Z")]
    [InlineData("2031-03-10T09:14:59Z", "2031-03-10T09:15:00Z")]
    [InlineData("2031-03-10T09:45:00Z", "2031-03-10T09:45:00Z")]
    [InlineData("2031-03-10T23:50:00Z", "2031-03-11T00:00:00Z")]
    [InlineData("2031-03-10T12:07:00+02:00", "2031-03-10T10:15:00Z")]
    [InlineData("2031-03-10T15:37:00+05:30", "2031-03-10T10:15:00Z")]
    public void CeilToQuarter_RoundsUpToTheNextUtcQuarterHour(string value, string expected)
    {
        var result = FreeSlotFinder.CeilToQuarter(DateTimeOffset.Parse(value, CultureInfo.InvariantCulture));

        result.Should().Be(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture));
        result.Offset.Should().Be(TimeSpan.Zero);
    }

    private static DateTimeOffset At(string time, DateOnly? day = null) =>
        new((day ?? Day).ToDateTime(TimeOnly.Parse(time, CultureInfo.InvariantCulture)), TimeSpan.Zero);

    private static TimeInterval Interval(string start, string end) => new(At(start), At(end));

    private static IEnumerable<string> StartTimes(IEnumerable<TimeInterval> slots) =>
        slots.Select(s => s.Start.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture));
}
