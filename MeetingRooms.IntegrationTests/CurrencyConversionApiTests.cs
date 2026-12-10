using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRooms.IntegrationTests;

// Room1 is free, Room2 is paid at 20.00 EUR per hour (see RoomSeed); every booking here lasts one hour.
// Each test uses its own date and its own fake rate provider.
public sealed class CurrencyConversionApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>
{
    private const int FreeRoomId = 1;
    private const int PaidRoomId = 2;

    [Fact]
    public async Task PaidBooking_InUsd_IsConvertedToEur_AndConversionIsStored()
    {
        var rates = new FakeExchangeRateProvider(0.9m);
        var client = await ClientAsync(rates);

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, 1), 50m, "usd"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        booking.Status.Should().Be("PendingPayment");
        booking.PriceEur.Should().Be(20.00m);
        booking.OriginalAmount.Should().Be(50m);
        booking.OriginalCurrency.Should().Be("USD");
        booking.AmountEur.Should().Be(45.00m);
        booking.ExchangeRate.Should().Be(0.9m);
        booking.ExchangeRateDate.Should().Be(FakeExchangeRateProvider.RateDate);
        booking.ExchangeRateSource.Should().Be(FakeExchangeRateProvider.SourceName);

        var stored = (await client.GetFromJsonAsync<BookingResponse>($"/api/bookings/{booking.Id}"))!;
        stored.Should().BeEquivalentTo(booking, o => o
            .Including(b => b.OriginalAmount)
            .Including(b => b.OriginalCurrency)
            .Including(b => b.AmountEur)
            .Including(b => b.ExchangeRate)
            .Including(b => b.ExchangeRateDate)
            .Including(b => b.ExchangeRateSource));
    }

    [Fact]
    public async Task PaidBooking_InEur_UsesRateOne_WithoutCallingProvider()
    {
        var rates = new FakeExchangeRateProvider(0.5m);
        var client = await ClientAsync(rates);

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, 2), 25m, "EUR"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        booking.ExchangeRate.Should().Be(1m);
        booking.AmountEur.Should().Be(25.00m);
        booking.OriginalCurrency.Should().Be("EUR");
        rates.Calls.Should().Be(0);
    }

    // The second case is a midpoint: AwayFromZero gives 0.123457 where banker's rounding would give 0.123456.
    [Theory]
    [InlineData("0.1234564999", "100000", "0.123456", "12345.60", 9)]
    [InlineData("0.1234565", "1000", "0.123457", "123.46", 10)]
    public async Task PaidBooking_RateIsRoundedToSixDecimals_BeforeAmountEurIsComputed(
        string providerRate, string amount, string expectedRate, string expectedAmountEur, int day)
    {
        var client = await ClientAsync(new FakeExchangeRateProvider(Dec(providerRate)));

        var response = await client.PostAsJsonAsync(
            "/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, day), Dec(amount), "USD"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        booking.ExchangeRate.Should().Be(Dec(expectedRate));
        booking.AmountEur.Should().Be(Dec(expectedAmountEur));
        booking.AmountEur.Should().Be(
            Math.Round(booking.OriginalAmount!.Value * booking.ExchangeRate!.Value, 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public async Task PaidBooking_OnOccupiedSlot_Returns409_WithoutCallingProvider()
    {
        var date = new DateOnly(2030, 6, 11);
        var rates = new FakeExchangeRateProvider(0.9m);
        var client = await ClientAsync(rates);
        (await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, 20m, "EUR")))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, 50m, "USD"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        rates.Calls.Should().Be(0);
    }

    [Fact]
    public async Task PaidBooking_AmountNotCoveringPriceAfterConversion_Returns400()
    {
        var date = new DateOnly(2030, 6, 3);
        var client = await ClientAsync(new FakeExchangeRateProvider(0.9m));

        // 22 USD * 0.9 = 19.80 EUR < 20.00 EUR
        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, 22m, "USD"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountBookingsAsync(PaidRoomId, date)).Should().Be(0);
    }

    [Fact]
    public async Task PaidBooking_WithoutAmountAndCurrency_Returns400()
    {
        var rates = new FakeExchangeRateProvider(0.9m);
        var client = await ClientAsync(rates);

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, 4), null, null));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        rates.Calls.Should().Be(0);
    }

    [Fact]
    public async Task PaidBooking_WhenRateProviderIsUnavailable_Returns503_AndCreatesNothing()
    {
        var date = new DateOnly(2030, 6, 5);
        var client = await ClientAsync(new FakeExchangeRateProvider
        {
            Error = new ExchangeRateUnavailableException("USD", "EUR", new TimeoutException())
        });

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, 50m, "USD"));

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await CountBookingsAsync(PaidRoomId, date)).Should().Be(0);
    }

    [Fact]
    public async Task PaidBooking_InUnsupportedCurrency_Returns400()
    {
        var client = await ClientAsync(new FakeExchangeRateProvider { Error = new UnsupportedCurrencyException("ABC", "EUR") });

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, 6), 50m, "ABC"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task FreeBooking_IgnoresAmountAndCurrency()
    {
        var rates = new FakeExchangeRateProvider { Error = new InvalidOperationException("Must not be called.") };
        var client = await ClientAsync(rates);

        var response = await client.PostAsJsonAsync("/api/bookings", Request(FreeRoomId, new DateOnly(2030, 6, 7), 1m, "USD"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        booking.Status.Should().Be("Confirmed");
        booking.PriceEur.Should().BeNull();
        booking.OriginalAmount.Should().BeNull();
        booking.OriginalCurrency.Should().BeNull();
        booking.AmountEur.Should().BeNull();
        booking.ExchangeRate.Should().BeNull();
        rates.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(50, null)]
    [InlineData(null, "USD")]
    [InlineData(0, "USD")]
    [InlineData(50, "US")]
    public async Task Booking_WithInvalidAmountOrCurrency_Returns400(int? amount, string? currency)
    {
        var client = await ClientAsync(new FakeExchangeRateProvider());

        var response = await client.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, new DateOnly(2030, 6, 8), amount, currency));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static decimal Dec(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private Task<HttpClient> ClientAsync(FakeExchangeRateProvider rates) =>
        factory.WithExchangeRates(rates).CreateAuthenticatedClientAsync(TestUsers.User1);

    private static CreateBookingRequest Request(int roomId, DateOnly date, decimal? amount, string? currency) => new(
        roomId,
        $"Meeting {date:yyyy-MM-dd}",
        new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
        new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero),
        amount,
        currency);

    private async Task<int> CountBookingsAsync(int roomId, DateOnly date)
    {
        var dayStart = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Bookings.CountAsync(b => b.RoomId == roomId && b.Start >= dayStart && b.Start < dayStart.AddDays(1));
    }
}
