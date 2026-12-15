using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

// The background job that stores Expired on overdue bookings. Room2 is paid; each test uses its own date in 2034.
public sealed class ExpirationJobTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>
{
    private const int PaidRoomId = 2;

    private static readonly TimeSpan PaymentWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan JobInterval = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Job_ExpiresOverdueBooking_CancelsItsOpenPayment_AndLeavesOthersAlone()
    {
        // Whole seconds, because timestamptz stores microseconds.
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var app = factory
            .WithFakeTime(clock)
            .WithWebHostBuilder(b => b
                .UseSetting("Booking:ExpirationJobEnabled", "true")
                .UseSetting("Booking:ExpirationJobInterval", JobInterval.ToString()));

        // Logging in starts the host, and with it the job's timer on the fake clock.
        var owner = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var date = new DateOnly(2034, 1, 10);
        var overdue = await CreatePaidBookingAsync(owner, date, hour: 9);
        var payment = await StartPaymentAsync(owner, overdue.Id);

        clock.Advance(TimeSpan.FromMinutes(10));
        var stillOpen = await CreatePaidBookingAsync(owner, date, hour: 11);

        // Past the first booking's deadline (but not the second's), then one more job interval.
        clock.Advance(PaymentWindow - TimeSpan.FromMinutes(10));
        clock.Advance(JobInterval);

        // No other request touches these bookings, so only the job can store the expiry.
        await EventuallyAsync(async () => (await factory.GetBookingAsync(overdue.Id)).Status == BookingStatus.Expired);
        (await factory.GetPaymentsAsync(overdue.Id)).Single(p => p.Id == payment.PaymentId)
            .Status.Should().Be(PaymentStatus.Cancelled);
        (await factory.GetBookingAsync(stillOpen.Id)).Status.Should().Be(BookingStatus.PendingPayment);
    }

    [Fact]
    public async Task Job_IsDisabledInTestsByDefault()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var app = factory.WithFakeTime(clock);
        var owner = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var booking = await CreatePaidBookingAsync(owner, new DateOnly(2034, 1, 11), hour: 9);

        clock.Advance(PaymentWindow + 5 * JobInterval);

        // Timers on a FakeTimeProvider run inside Advance, so an enabled job would have been triggered by now;
        // a short grace period covers its asynchronous database write.
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        (await factory.GetBookingAsync(booking.Id)).Status.Should().Be(BookingStatus.PendingPayment);
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the expiration job should have run by now");
            await Task.Delay(50);
        }
    }

    private static async Task<BookingResponse> CreatePaidBookingAsync(HttpClient client, DateOnly date, int hour)
    {
        var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);
        var request = new CreateBookingRequest(
            PaidRoomId, $"Paid {start:O}", start, start.AddHours(1), Amount: 20m, Currency: "EUR");

        var response = await client.PostAsJsonAsync("/api/bookings", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    private static async Task<PaymentResponse> StartPaymentAsync(HttpClient client, int bookingId)
    {
        var response = await client.PostAsync($"/api/bookings/{bookingId}/payments", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<PaymentResponse>())!;
    }
}
