using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace MeetingRooms.IntegrationTests;

// Cancellation, payment start and payment notifications serialize on the room lock.
// Uses Room2 (paid, 20.00 EUR per hour) and the Mock provider. Each test uses its own date in 2032.
// Webhooks are sent without a JWT, as a real provider would send them.
public sealed class ConcurrentPaymentsApiTests(MeetingRoomsApiFactory factory, ITestOutputHelper output)
    : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private const int PaidRoomId = 2;

    // Bounds every wait while a request is blocked on the room lock: at most two of them (4 s) pass before the lock
    // is released, inside lock_timeout (5 s), so a blocked request is never answered 503 first.
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(2);

    private HttpClient _owner = null!;
    private HttpClient _otherUser = null!;
    private HttpClient _provider = null!;
    private string _secret = null!;

    public async Task InitializeAsync()
    {
        _owner = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);
        _otherUser = await factory.CreateAuthenticatedClientAsync(TestUsers.User2);
        _provider = factory.CreateClient();
        _secret = factory.Services.GetRequiredService<IConfiguration>()[MockWebhook.SecretKey]!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CancelAndSuccessWebhook_Concurrently_EveryPairEndsInValidState()
    {
        var date = new DateOnly(2032, 1, 10);
        var pairs = await CreateBookingsWithPaymentsAsync(date, count: 50);

        var statuses = await RunConcurrentlyAsync(pairs.SelectMany(p => new Func<Task<HttpStatusCode>>[]
        {
            () => CancelAsync(_owner, p.Booking.Id),
            () => SendWebhookAsync(p.Payment.ProviderPaymentId, "succeeded")
        }));

        statuses.Should().OnlyContain(s => s == HttpStatusCode.OK);
        foreach (var (booking, payment) in pairs)
        {
            var state = await StateAsync(booking.Id, payment.PaymentId);
            state.Should().BeOneOf(
                (BookingStatus.Cancelled, PaymentStatus.RefundRequired),
                (BookingStatus.Confirmed, PaymentStatus.Succeeded));
        }

        (await factory.CountActiveOverlapsAsync(PaidRoomId, date)).Should().Be(0);
    }

    [Fact]
    public async Task LateSuccessWebhook_AfterCancelAndRebooking_RequiresRefund_AndKeepsOnlyNewBooking()
    {
        var date = new DateOnly(2032, 1, 11);
        var original = await CreatePaidBookingAsync(_owner, Slot(date, 0));
        var payment = await StartPaymentAsync(_owner, original.Id);
        (await CancelAsync(_owner, original.Id)).Should().Be(HttpStatusCode.OK);
        var replacement = await CreatePaidBookingAsync(_otherUser, Slot(date, 0));

        (await SendWebhookAsync(payment.ProviderPaymentId, "succeeded")).Should().Be(HttpStatusCode.OK);

        (await StateAsync(original.Id, payment.PaymentId)).Should().Be((BookingStatus.Cancelled, PaymentStatus.RefundRequired));
        (await factory.GetBookingAsync(replacement.Id)).Status.Should().Be(BookingStatus.PendingPayment);
        (await factory.CountActiveAsync(PaidRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task IdenticalSuccessWebhooks_Concurrently_TransitionExactlyOnce()
    {
        var logs = new CapturingLoggerProvider();
        var app = factory.WithLogCapture(logs);
        var owner = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var provider = app.CreateClient();
        var booking = await CreatePaidBookingAsync(owner, Slot(new DateOnly(2032, 1, 12), 0));
        var payment = await StartPaymentAsync(owner, booking.Id);
        var body = MockWebhook.Body(payment.ProviderPaymentId, "succeeded", "tx_same");

        var statuses = await RunConcurrentlyAsync(Enumerable.Range(0, 20).Select(_ => (Func<Task<HttpStatusCode>>)(async () =>
        {
            using var response = await provider.SendAsync(MockWebhook.Request(body, MockWebhook.Sign(body, _secret)));
            return response.StatusCode;
        })));

        statuses.Should().OnlyContain(s => s == HttpStatusCode.OK);
        (await StateAsync(booking.Id, payment.PaymentId)).Should().Be((BookingStatus.Confirmed, PaymentStatus.Succeeded));

        // One notification made the transition; each of the other 19 found the payment already settled.
        var paymentLogs = logs.Entries.Where(e => e.Category == typeof(PaymentService).FullName).ToList();
        paymentLogs.Count(e => e.Message.StartsWith("Ignoring notification")).Should().Be(19);
        paymentLogs.Should().NotContain(e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task SuccessAndFailureWebhooks_Concurrently_NeverMixStates()
    {
        var date = new DateOnly(2032, 1, 13);
        var pairs = await CreateBookingsWithPaymentsAsync(date, count: 25);

        var statuses = await RunConcurrentlyAsync(pairs.SelectMany(p => new Func<Task<HttpStatusCode>>[]
        {
            () => SendWebhookAsync(p.Payment.ProviderPaymentId, "succeeded"),
            () => SendWebhookAsync(p.Payment.ProviderPaymentId, "failed")
        }));

        statuses.Should().OnlyContain(s => s == HttpStatusCode.OK);
        foreach (var (booking, payment) in pairs)
        {
            var state = await StateAsync(booking.Id, payment.PaymentId);
            // Success first: confirmed, and the failure is a duplicate. Failure first: the success that follows means
            // money was taken for a failed booking, so it needs a refund. Never a confirmed booking without its payment.
            state.Should().BeOneOf(
                (BookingStatus.Confirmed, PaymentStatus.Succeeded),
                (BookingStatus.PaymentFailed, PaymentStatus.RefundRequired));
        }
    }

    [Fact]
    public async Task StartPaymentAndCancel_Concurrently_LeaveNoPendingPaymentForCancelledBooking()
    {
        var date = new DateOnly(2032, 1, 14);
        var bookings = new List<BookingResponse>();
        for (var i = 0; i < 30; i++)
            bookings.Add(await CreatePaidBookingAsync(_owner, Slot(date, i)));

        var startStatuses = new HttpStatusCode[bookings.Count];
        var cancelStatuses = new HttpStatusCode[bookings.Count];

        await RunConcurrentlyAsync(bookings.SelectMany((b, i) => new Func<Task<HttpStatusCode>>[]
        {
            async () =>
            {
                using var response = await _owner.PostAsync($"/api/bookings/{b.Id}/payments", content: null);
                return startStatuses[i] = response.StatusCode;
            },
            async () => cancelStatuses[i] = await CancelAsync(_owner, b.Id)
        }));

        // Cancel always wins eventually; a start either came first (201, its payment is then cancelled) or lost (409).
        cancelStatuses.Should().OnlyContain(s => s == HttpStatusCode.OK);
        startStatuses.Should().OnlyContain(s => s == HttpStatusCode.Created || s == HttpStatusCode.Conflict);
        foreach (var booking in bookings)
        {
            (await factory.GetBookingAsync(booking.Id)).Status.Should().Be(BookingStatus.Cancelled);
            (await factory.GetPaymentsAsync(booking.Id)).Where(p => p.Status != PaymentStatus.Cancelled).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task StartPaymentThenCancel_UnderRoomLock_CancelsTheOpenPayment()
    {
        var booking = await CreatePaidBookingAsync(_owner, Slot(new DateOnly(2032, 1, 17), 0));

        await using var roomLock = await RoomLockHolder.LockAsync(factory.ConnectionString, PaidRoomId);

        // Both requests pass their checks before the lock and then queue on it: start-payment first, then cancel.
        var start = _owner.PostAsync($"/api/bookings/{booking.Id}/payments", content: null);
        await roomLock.WaitUntilWaitingAsync(sessions: 1, StepTimeout);
        var cancel = _owner.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);
        await roomLock.WaitUntilWaitingAsync(sessions: 2, StepTimeout);

        start.IsCompleted.Should().BeFalse();
        cancel.IsCompleted.Should().BeFalse();

        await roomLock.ReleaseAsync();

        using var startResponse = await start.WaitAsync(StepTimeout);
        using var cancelResponse = await cancel.WaitAsync(StepTimeout);

        cancelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.GetBookingAsync(booking.Id)).Status.Should().Be(BookingStatus.Cancelled);
        var payments = await factory.GetPaymentsAsync(booking.Id);

        // PostgreSQL serves waiters for one row in arrival order in practice, but does not document it as a
        // guarantee, so both orders are accepted. Either way no Pending payment is left for the cancelled booking.
        if (startResponse.StatusCode == HttpStatusCode.Created)
        {
            output.WriteLine("Order: start-payment, then cancel.");
            payments.Should().ContainSingle().Which.Status.Should().Be(PaymentStatus.Cancelled);
        }
        else
        {
            output.WriteLine("Order: cancel, then start-payment.");
            startResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
            payments.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task CancelConfirmedPaidBooking_RequiresRefund_AndKeepsTheCharge()
    {
        var booking = await CreatePaidBookingAsync(_owner, Slot(new DateOnly(2032, 1, 15), 0));
        var payment = await StartPaymentAsync(_owner, booking.Id);
        (await SendWebhookAsync(payment.ProviderPaymentId, "succeeded", "tx_charge")).Should().Be(HttpStatusCode.OK);
        var charged = (await factory.GetPaymentsAsync(booking.Id)).Single();

        (await CancelAsync(_owner, booking.Id)).Should().Be(HttpStatusCode.OK);

        (await StateAsync(booking.Id, payment.PaymentId)).Should().Be((BookingStatus.Cancelled, PaymentStatus.RefundRequired));
        var refund = (await factory.GetPaymentsAsync(booking.Id)).Single();
        refund.ProviderTransactionId.Should().Be("tx_charge");
        refund.CompletedAt.Should().Be(charged.CompletedAt);
    }

    [Fact]
    public async Task CancelPendingBookingWithOpenCheckout_CancelsPayment_AndLateSuccessRequiresRefund()
    {
        var booking = await CreatePaidBookingAsync(_owner, Slot(new DateOnly(2032, 1, 16), 0));
        var payment = await StartPaymentAsync(_owner, booking.Id);

        (await CancelAsync(_owner, booking.Id)).Should().Be(HttpStatusCode.OK);
        (await StateAsync(booking.Id, payment.PaymentId)).Should().Be((BookingStatus.Cancelled, PaymentStatus.Cancelled));

        (await SendWebhookAsync(payment.ProviderPaymentId, "failed")).Should().Be(HttpStatusCode.OK);
        (await StateAsync(booking.Id, payment.PaymentId)).Should().Be((BookingStatus.Cancelled, PaymentStatus.Cancelled));

        (await SendWebhookAsync(payment.ProviderPaymentId, "succeeded")).Should().Be(HttpStatusCode.OK);
        (await StateAsync(booking.Id, payment.PaymentId)).Should().Be((BookingStatus.Cancelled, PaymentStatus.RefundRequired));
    }

    private static Task<HttpStatusCode[]> RunConcurrentlyAsync(IEnumerable<Func<Task<HttpStatusCode>>> operations) =>
        Concurrently.RunAsync(operations);

    private async Task<List<(BookingResponse Booking, PaymentResponse Payment)>> CreateBookingsWithPaymentsAsync(
        DateOnly date, int count)
    {
        var pairs = new List<(BookingResponse, PaymentResponse)>();
        for (var i = 0; i < count; i++)
        {
            var booking = await CreatePaidBookingAsync(_owner, Slot(date, i));
            pairs.Add((booking, await StartPaymentAsync(_owner, booking.Id)));
        }

        return pairs;
    }

    // Up to 57 disjoint 20-minute slots per day, 25 minutes apart.
    private static (DateTimeOffset Start, DateTimeOffset End) Slot(DateOnly date, int index)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddMinutes(25 * index);
        return (start, start.AddMinutes(20));
    }

    private static async Task<BookingResponse> CreatePaidBookingAsync(
        HttpClient client, (DateTimeOffset Start, DateTimeOffset End) slot)
    {
        var request = new CreateBookingRequest(
            PaidRoomId, $"Paid {slot.Start:O}", slot.Start, slot.End, Amount: 100m, Currency: "EUR");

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

    private static async Task<HttpStatusCode> CancelAsync(HttpClient client, int bookingId)
    {
        using var response = await client.PostAsync($"/api/bookings/{bookingId}/cancel", content: null);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> SendWebhookAsync(string providerPaymentId, string status, string transactionId = "tx_1")
    {
        var body = MockWebhook.Body(providerPaymentId, status, transactionId);
        using var response = await _provider.SendAsync(MockWebhook.Request(body, MockWebhook.Sign(body, _secret)));
        return response.StatusCode;
    }

    private async Task<(BookingStatus Booking, PaymentStatus Payment)> StateAsync(int bookingId, int paymentId)
    {
        var booking = await factory.GetBookingAsync(bookingId);
        var payment = (await factory.GetPaymentsAsync(bookingId)).Single(p => p.Id == paymentId);
        return (booking.Status, payment.Status);
    }
}
