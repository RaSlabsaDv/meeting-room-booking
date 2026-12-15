using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Authorization;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Domain.Payments;
using Microsoft.Extensions.Logging;

namespace MeetingRooms.Domain.Services;

public sealed class PaymentService(
    IPaymentRepository payments,
    IBookingRepository bookings,
    IPaymentProviderResolver providers,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<PaymentService> logger) : IPaymentService
{
    public async Task<Payment> StartPaymentAsync(int bookingId, CancellationToken ct = default)
    {
        var booking = await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

        // Admins may view and cancel any booking, but paying stays with the owner.
        currentUser.EnsureOwner(booking);

        if (booking.Status != BookingStatus.PendingPayment)
            throw new InvalidBookingStateException(bookingId, booking.Status, BookingStatus.Confirmed);

        var now = timeProvider.GetUtcNow();
        if (now >= booking.PaymentExpiresAt)
            throw new PaymentWindowExpiredException(bookingId, booking.PaymentExpiresAt!.Value);

        // A repeated start returns the same checkout instead of creating a second payment at the provider.
        var pending = await payments.GetPendingForBookingAsync(bookingId, ct);
        if (pending is not null)
            return pending;

        var provider = providers.GetDefault();
        var amountEur = booking.PriceEur!.Value;
        var created = await provider.CreatePaymentAsync(booking.Id, amountEur, booking.Title, ct);

        var payment = Payment.Create(
            booking.Id, provider.Name, created.ProviderPaymentId, created.CheckoutUrl, amountEur, now);

        // A concurrent call may have saved its Pending payment between our check and this insert.
        if (!await payments.TryAddPendingAsync(payment, ct))
            return await payments.GetPendingForBookingAsync(bookingId, ct)
                ?? throw new InvalidOperationException($"Pending payment for booking {bookingId} was not found after a conflict.");

        return payment;
    }

    public async Task<Payment> GetByProviderPaymentIdAsync(
        string providerName, string providerPaymentId, CancellationToken ct = default)
    {
        var provider = providers.Get(providerName);

        var payment = await payments.GetByProviderPaymentIdAsync(provider.Name, providerPaymentId, ct)
            ?? throw new NotFoundException(nameof(Payment), providerPaymentId);

        var booking = await bookings.GetByIdAsync(payment.BookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), payment.BookingId);

        currentUser.EnsureOwnerOrAdmin(booking);

        return payment;
    }

    // No user check: the caller is the provider, authenticated by the signature that ParseAndVerify checks.
    public async Task HandleNotificationAsync(
        string providerName, string rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken ct = default)
    {
        var provider = providers.Get(providerName);
        var notification = provider.ParseAndVerify(rawBody, headers);

        var payment = await payments.GetByProviderPaymentIdAsync(provider.Name, notification.ProviderPaymentId, ct)
            ?? throw new NotFoundException(nameof(Payment), notification.ProviderPaymentId);

        // Providers retry webhooks, so a notification for a completed payment is a duplicate.
        if (payment.Status != PaymentStatus.Pending)
        {
            logger.LogInformation(
                "Ignoring notification for payment {PaymentId}: it is already {Status}.", payment.Id, payment.Status);
            return;
        }

        var booking = await bookings.GetByIdAsync(payment.BookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), payment.BookingId);

        var now = timeProvider.GetUtcNow();

        switch (notification.Outcome)
        {
            case PaymentNotificationOutcome.Succeeded:
                ApplySuccess(payment, booking, notification.ProviderTransactionId, now);
                break;

            case PaymentNotificationOutcome.Failed:
                payment.Fail(notification.ProviderTransactionId, now);
                if (booking.Status == BookingStatus.PendingPayment)
                    booking.FailPayment();
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(notification), notification.Outcome, "Unknown payment notification outcome.");
        }

        // Payment and booking share one DbContext, so this saves both atomically.
        await payments.SaveChangesAsync(ct);
    }

    private void ApplySuccess(Payment payment, Booking booking, string? providerTransactionId, DateTimeOffset now)
    {
        if (booking.Status != BookingStatus.PendingPayment)
        {
            payment.RequireRefund(providerTransactionId, now);
            logger.LogWarning(
                "Payment {PaymentId} succeeded, but booking {BookingId} is {BookingStatus}. Refund required.",
                payment.Id, booking.Id, booking.Status);
            return;
        }

        try
        {
            booking.ConfirmPayment(now);
            payment.Succeed(providerTransactionId, now);
        }
        catch (PaymentWindowExpiredException)
        {
            booking.Expire(now);
            payment.RequireRefund(providerTransactionId, now);
            logger.LogWarning(
                "Payment {PaymentId} succeeded after booking {BookingId} payment window expired at {PaymentExpiresAt}. "
                + "Booking expired, refund required.",
                payment.Id, booking.Id, booking.PaymentExpiresAt);
        }
    }
}
