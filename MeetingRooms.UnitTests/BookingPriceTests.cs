using System.Globalization;
using FluentAssertions;
using MeetingRooms.Domain.Currencies;
using MeetingRooms.Domain.Entities;

namespace MeetingRooms.UnitTests;

public sealed class BookingPriceTests
{
    [Theory]
    [InlineData("20.00", 60, "20.00")]
    [InlineData("20.00", 90, "30.00")]   // pro rata
    [InlineData("20.00", 15, "5.00")]
    [InlineData("35.50", 1440, "852.00")]
    [InlineData("33.33", 20, "11.11")]   // 11.11 exactly
    public void CalculatePrice_ChargesPartialHoursProRata(string pricePerHour, int minutes, string expected) =>
        Booking.CalculatePrice(Dec(pricePerHour), TimeSpan.FromMinutes(minutes)).Should().Be(Dec(expected));

    [Theory]
    [InlineData("35.50", 15, "8.88")]    // 8.875
    [InlineData("35.50", 45, "26.63")]   // 26.625
    [InlineData("10.01", 30, "5.01")]    // 5.005: banker's rounding would give 5.00
    [InlineData("0.01", 30, "0.01")]     // 0.005: banker's rounding would give 0.00
    public void CalculatePrice_RoundsMidpointsAwayFromZero(string pricePerHour, int minutes, string expected) =>
        Booking.CalculatePrice(Dec(pricePerHour), TimeSpan.FromMinutes(minutes)).Should().Be(Dec(expected));

    [Fact]
    public void CalculatePrice_MatchesThePriceOfACreatedBooking()
    {
        var room = Room.Create("Paid", capacity: 10, pricePerHourEur: 35.50m);
        var start = new DateTimeOffset(2031, 3, 10, 9, 0, 0, TimeSpan.Zero);
        var duration = TimeSpan.FromMinutes(45);
        var offered = new CurrencyConversion(100m, "EUR", 100m, 1m, new DateOnly(2031, 3, 10), "Identity");

        var booking = Booking.Create(room, userId: 1, "Planning", start, start + duration, start.AddMinutes(15), offered);

        booking.PriceEur.Should().Be(Booking.CalculatePrice(35.50m, duration));
    }

    // Invariant culture: the test data uses '.' whatever the machine's locale.
    private static decimal Dec(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
