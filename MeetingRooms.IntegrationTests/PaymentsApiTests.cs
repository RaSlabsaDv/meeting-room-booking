using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

// Uses the Mock provider and Room2 (paid, 20.00 EUR per hour). Each test uses its own date.
// Webhooks are sent without a JWT, as a real provider would send them.
public sealed class PaymentsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private const int PaidRoomId = 2;

    private HttpClient _owner = null!;
    private HttpClient _otherUser = null!;
    private HttpClient _admin = null!;
    private HttpClient _provider = null!;
    private string _secret = null!;

    public async Task InitializeAsync()
    {
        _owner = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);
        _otherUser = await factory.CreateAuthenticatedClientAsync(TestUsers.User2);
        _admin = await factory.CreateAuthenticatedClientAsync(TestUsers.Admin);
        _provider = factory.CreateClient();
        _secret = factory.Services.GetRequiredService<IConfiguration>()[MockWebhook.SecretKey]!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SuccessWebhook_ConfirmsBooking_AndItAppearsInSchedule()
    {
        var date = new DateOnly(2030, 5, 1);
        var booking = await CreatePaidBookingAsync(_owner, date);
        var payment = await StartPaymentAsync(_owner, booking.Id);

        var response = await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("Confirmed");
        (await GetScheduleAsync(_owner, date)).Should().ContainSingle(b => b.Id == booking.Id);
        (await GetPaymentsAsync(booking.Id)).Should().ContainSingle()
            .Which.Status.Should().Be(PaymentStatus.Succeeded);
    }

    [Fact]
    public async Task FailureWebhook_FailsBooking_AndSlotCanBeBookedAgain()
    {
        var date = new DateOnly(2030, 5, 2);
        var booking = await CreatePaidBookingAsync(_owner, date);
        var payment = await StartPaymentAsync(_owner, booking.Id);

        var response = await SendWebhookAsync(_provider, payment.ProviderPaymentId, "failed");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("PaymentFailed");
        (await GetPaymentsAsync(booking.Id)).Single().Status.Should().Be(PaymentStatus.Failed);
        await CreatePaidBookingAsync(_otherUser, date);
    }

    [Fact]
    public async Task DuplicateSuccessWebhook_Returns200_AndChangesNothing()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 3));
        var payment = await StartPaymentAsync(_owner, booking.Id);
        (await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded", transactionId: "tx_first"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var afterFirst = (await GetPaymentsAsync(booking.Id)).Single();

        var response = await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded", transactionId: "tx_second");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("Confirmed");
        var payments = await GetPaymentsAsync(booking.Id);
        payments.Should().ContainSingle();
        payments[0].Status.Should().Be(PaymentStatus.Succeeded);
        payments[0].ProviderTransactionId.Should().Be("tx_first");
        payments[0].CompletedAt.Should().Be(afterFirst.CompletedAt);
    }

    [Fact]
    public async Task FailureWebhook_AfterSuccess_Returns200_AndIsIgnored()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 4));
        var payment = await StartPaymentAsync(_owner, booking.Id);
        (await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await SendWebhookAsync(_provider, payment.ProviderPaymentId, "failed");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("Confirmed");
        (await GetPaymentsAsync(booking.Id)).Single().Status.Should().Be(PaymentStatus.Succeeded);
    }

    [Fact]
    public async Task SuccessWebhook_AfterFailure_Returns200_AndRequiresRefund()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 13));
        var payment = await StartPaymentAsync(_owner, booking.Id);
        (await SendWebhookAsync(_provider, payment.ProviderPaymentId, "failed", transactionId: "tx_failed"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Some providers let a failed payment succeed later, for example with another card: the money is taken.
        var response = await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded", transactionId: "tx_paid");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("PaymentFailed");
        var refund = (await GetPaymentsAsync(booking.Id)).Single();
        refund.Status.Should().Be(PaymentStatus.RefundRequired);
        refund.ProviderTransactionId.Should().Be("tx_paid");
    }

    [Fact]
    public async Task Webhook_WithInvalidSignature_Returns400_AndChangesNothing()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 5));
        var payment = await StartPaymentAsync(_owner, booking.Id);
        var body = MockWebhook.Body(payment.ProviderPaymentId, "succeeded");

        var wrongSignature = await _provider.SendAsync(MockWebhook.Request(body, MockWebhook.Sign(body, "wrong-secret")));
        var missingSignature = await _provider.SendAsync(MockWebhook.Request(body, signature: null));

        wrongSignature.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        missingSignature.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("PendingPayment");
        (await GetPaymentsAsync(booking.Id)).Single().Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task LateSuccessWebhook_ExpiresBooking_AndRequiresRefund()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var app = factory.WithFakeTime(clock);
        var owner = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var date = new DateOnly(2030, 5, 6);
        var booking = await CreatePaidBookingAsync(owner, date);
        var payment = await StartPaymentAsync(owner, booking.Id);

        clock.Advance(TimeSpan.FromMinutes(16));
        var response = await SendWebhookAsync(app.CreateClient(), payment.ProviderPaymentId, "succeeded");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(owner, booking.Id)).Status.Should().Be("Expired");
        (await GetPaymentsAsync(booking.Id)).Single().Status.Should().Be(PaymentStatus.RefundRequired);
        (await GetScheduleAsync(owner, date)).Should().BeEmpty();
    }

    [Fact]
    public async Task StartPayment_ForAnotherUsersBooking_Returns403()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 7));

        var response = await _otherUser.PostAsync($"/api/bookings/{booking.Id}/payments", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetPaymentsAsync(booking.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task StartPayment_Twice_ReturnsSamePayment()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 8));

        var first = await StartPaymentAsync(_owner, booking.Id);
        var second = await StartPaymentAsync(_owner, booking.Id);

        first.Provider.Should().Be("Mock");
        first.Status.Should().Be("Pending");
        first.AmountEur.Should().Be(20.00m);
        first.CheckoutUrl.Should().EndWith(first.ProviderPaymentId);
        second.PaymentId.Should().Be(first.PaymentId);
        second.ProviderPaymentId.Should().Be(first.ProviderPaymentId);
        second.CheckoutUrl.Should().Be(first.CheckoutUrl);
        (await GetPaymentsAsync(booking.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Schedule_SeenByAnotherUser_HasNoOwnerPaymentOrCurrencyData()
    {
        var date = new DateOnly(2030, 5, 9);
        var booking = await CreatePaidBookingAsync(_owner, date);
        var payment = await StartPaymentAsync(_owner, booking.Id);
        (await SendWebhookAsync(_provider, payment.ProviderPaymentId, "succeeded")).EnsureSuccessStatusCode();

        var json = await _otherUser.GetStringAsync($"/api/rooms/{PaidRoomId}/bookings?date={date:yyyy-MM-dd}");

        var entry = JsonDocument.Parse(json).RootElement.EnumerateArray().Should().ContainSingle().Subject;
        entry.EnumerateObject().Select(p => p.Name).Should()
            .BeEquivalentTo("id", "roomId", "title", "start", "end", "status");
        entry.GetProperty("id").GetInt32().Should().Be(booking.Id);
    }

    [Fact]
    public async Task MockComplete_ByAnotherUser_Returns403_AndNothingChanges()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 10));
        var payment = await StartPaymentAsync(_owner, booking.Id);

        var response = await CompleteMockPaymentAsync(_otherUser, payment.ProviderPaymentId, "succeeded");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("PendingPayment");
        (await GetPaymentsAsync(booking.Id)).Should().ContainSingle()
            .Which.Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task MockComplete_ByOwner_Returns200_AndConfirmsBooking()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 11));
        var payment = await StartPaymentAsync(_owner, booking.Id);

        var response = await CompleteMockPaymentAsync(_owner, payment.ProviderPaymentId, "succeeded");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_owner, booking.Id)).Status.Should().Be("Confirmed");
    }

    [Fact]
    public async Task MockComplete_ByAdmin_Returns200()
    {
        var booking = await CreatePaidBookingAsync(_owner, new DateOnly(2030, 5, 12));
        var payment = await StartPaymentAsync(_owner, booking.Id);

        var response = await CompleteMockPaymentAsync(_admin, payment.ProviderPaymentId, "failed");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetBookingAsync(_admin, booking.Id)).Status.Should().Be("PaymentFailed");
    }

    private static Task<HttpResponseMessage> CompleteMockPaymentAsync(
        HttpClient client, string providerPaymentId, string outcome) =>
        client.PostAsync($"/api/payments/mock/{providerPaymentId}/complete?outcome={outcome}", content: null);

    private static async Task<BookingResponse> CreatePaidBookingAsync(HttpClient client, DateOnly date)
    {
        var request = new CreateBookingRequest(
            PaidRoomId,
            $"Paid meeting {date:yyyy-MM-dd}",
            new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
            new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero),
            Amount: 20.00m,
            Currency: "EUR");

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

    private Task<HttpResponseMessage> SendWebhookAsync(
        HttpClient client, string providerPaymentId, string status, string transactionId = "tx_1")
    {
        var body = MockWebhook.Body(providerPaymentId, status, transactionId);
        return client.SendAsync(MockWebhook.Request(body, MockWebhook.Sign(body, _secret)));
    }

    private static async Task<BookingResponse> GetBookingAsync(HttpClient client, int bookingId) =>
        (await client.GetFromJsonAsync<BookingResponse>($"/api/bookings/{bookingId}"))!;

    private static async Task<List<ScheduleEntryResponse>> GetScheduleAsync(HttpClient client, DateOnly date) =>
        (await client.GetFromJsonAsync<List<ScheduleEntryResponse>>($"/api/rooms/{PaidRoomId}/bookings?date={date:yyyy-MM-dd}"))!;

    private async Task<List<Payment>> GetPaymentsAsync(int bookingId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId).ToListAsync();
    }
}
