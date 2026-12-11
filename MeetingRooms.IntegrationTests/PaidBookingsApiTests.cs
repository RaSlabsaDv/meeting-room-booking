using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

// Room1 is free, Room2 is paid at 20.00 EUR per hour (see RoomSeed). Each test uses its own date.
public sealed class PaidBookingsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private const int FreeRoomId = 1;
    private const int PaidRoomId = 2;

    private HttpClient _client = null!;
    private HttpClient _otherUser = null!;

    public async Task InitializeAsync()
    {
        _client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);
        _otherUser = await factory.CreateAuthenticatedClientAsync(TestUsers.User2);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CreateBooking_InFreeRoom_IsConfirmedWithoutPrice()
    {
        var booking = await CreateBookingAsync(_client, FreeRoomId, new DateOnly(2030, 4, 1), from: 9, to: 10);

        booking.Status.Should().Be("Confirmed");
        booking.PriceEur.Should().BeNull();
        booking.PaymentExpiresAt.Should().BeNull();
    }

    [Fact]
    public async Task CreateBooking_InPaidRoom_IsPendingPaymentWithPriceAndExpiry()
    {
        var request = new CreateBookingRequest(
            PaidRoomId, "Paid meeting", At(new DateOnly(2030, 4, 2), 9), At(new DateOnly(2030, 4, 2), 10).AddMinutes(30),
            Amount: 30.00m, Currency: "EUR");

        var response = await _client.PostAsJsonAsync("/api/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        booking.Status.Should().Be("PendingPayment");
        booking.PriceEur.Should().Be(30.00m);
        booking.PaymentExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task CreateBooking_OverlappingPendingPayment_Returns409()
    {
        var date = new DateOnly(2030, 4, 3);
        await CreateBookingAsync(_client, PaidRoomId, date, from: 9, to: 11);

        var response = await _otherUser.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, from: 10, to: 12));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GetSchedule_ShowsOnlyConfirmedBookings()
    {
        var date = new DateOnly(2030, 4, 4);
        await CreateBookingAsync(_client, PaidRoomId, date, from: 9, to: 10);

        var schedule = await GetScheduleAsync(PaidRoomId, date);

        schedule.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelBooking_PendingPayment_Returns200_AndFreesSlot()
    {
        var date = new DateOnly(2030, 4, 5);
        var booking = await CreateBookingAsync(_client, PaidRoomId, date, from: 9, to: 10);

        var response = await _client.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<BookingResponse>())!.Status.Should().Be("Cancelled");
        await CreateBookingAsync(_otherUser, PaidRoomId, date, from: 9, to: 10);
    }

    [Fact]
    public async Task CancelBooking_AlreadyCancelled_Returns409()
    {
        var booking = await CreateBookingAsync(_client, FreeRoomId, new DateOnly(2030, 4, 6), from: 9, to: 10);
        (await _client.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await _client.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateBooking_OverlappingExpiredPendingPayment_Returns201()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var app = factory.WithFakeTime(clock);
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var otherUser = await app.CreateAuthenticatedClientAsync(TestUsers.User2);
        var date = new DateOnly(2030, 4, 7);
        await CreateBookingAsync(client, PaidRoomId, date, from: 9, to: 10);

        clock.Advance(TimeSpan.FromMinutes(16));
        var response = await otherUser.PostAsJsonAsync("/api/bookings", Request(PaidRoomId, date, from: 9, to: 10));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // Paid rooms get an amount that covers any booking made here.
    private static CreateBookingRequest Request(int roomId, DateOnly date, int from, int to) =>
        new(roomId, $"Meeting {date:yyyy-MM-dd} {from:00}-{to:00}", At(date, from), At(date, to),
            Amount: roomId == PaidRoomId ? 100m : null,
            Currency: roomId == PaidRoomId ? "EUR" : null);

    private static DateTimeOffset At(DateOnly date, int hour) =>
        new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    private static async Task<BookingResponse> CreateBookingAsync(
        HttpClient client, int roomId, DateOnly date, int from, int to)
    {
        var response = await client.PostAsJsonAsync("/api/bookings", Request(roomId, date, from, to));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    private async Task<List<ScheduleEntryResponse>> GetScheduleAsync(int roomId, DateOnly date) =>
        (await _client.GetFromJsonAsync<List<ScheduleEntryResponse>>($"/api/rooms/{roomId}/bookings?date={date:yyyy-MM-dd}"))!;
}
