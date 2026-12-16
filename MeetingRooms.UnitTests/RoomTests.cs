using System.Globalization;
using FluentAssertions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.UnitTests;

public sealed class RoomTests
{
    [Theory]
    [InlineData("1.00")]
    [InlineData("1.01")]
    [InlineData("35.50")]
    public void PaidRoom_WithAtLeastOneEuroPerHour_IsCreated(string price)
    {
        var room = Room.Create("Paid", capacity: 4, pricePerHourEur: Dec(price));

        room.PricePerHourEur.Should().Be(Dec(price));
        room.IsPaid.Should().BeTrue();
    }

    [Theory]
    [InlineData("0.99")]
    [InlineData("0.01")]
    [InlineData("0")]
    [InlineData("-5")]
    public void PaidRoom_BelowOneEuroPerHour_IsRejected(string price)
    {
        var create = () => Room.Create("Paid", capacity: 4, pricePerHourEur: Dec(price));

        create.Should().Throw<DomainValidationException>().WithMessage("*at least 1.00 EUR*");
    }

    [Fact]
    public void FreeRoom_HasNoPrice()
    {
        var room = Room.Create("Free", capacity: 4);

        room.PricePerHourEur.Should().BeNull();
        room.IsPaid.Should().BeFalse();
    }

    [Fact]
    public void ShortestBookingInTheCheapestPaidRoom_CostsMoreThanZero()
    {
        Booking.CalculatePrice(Room.MinPricePerHourEur, TimeSpan.FromMinutes(15)).Should().Be(0.25m);
    }

    private static decimal Dec(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
