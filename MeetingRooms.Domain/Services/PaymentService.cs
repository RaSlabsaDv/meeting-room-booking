using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Authorization;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Domain.Payments;
using Microsoft.Extensions.Logging;

namespace MeetingRooms.Domain.Services;

// Every change to a booking or its payments runs under the booking's room lock (room, then booking, then payment),
// the same lock BookingService takes, and never while waiting for the payment provider.
public sealed class PaymentService(
    IPaymentRepository payments,
    IBookingRepository bookings,
    IPaymentProviderResolver providers,
    IRoomLock roomLock,
    IUnitOfWork unitOfWork,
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
        EnsurePayable(booking, timeProvider.GetUtcNow());

        // A repeated start returns the same checkout instead of creating a second payment at the provider.
        var pending = await payments.GetPendingForBookingAsync(bookingId, ct);
        if (pending is not null)
            return pending;

        // The network call happens outside the transaction, so it never holds the room lock.
        var provider = providers.GetDefault();
        var amountEur = booking.PriceEur!.Value;
        var created = await provider.CreatePaymentAsync(booking.Id, amountEur, booking.Title, ct);

        Payment? result = null;

        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async txCt =>
            {
                _ = await roomLock.AcquireAsync(booking.RoomId, txCt)
                    ?? throw new NotFoundException(nameof(Room), booking.RoomId);

                var locked = await bookings.GetForUpdateAsync(bookingId, txCt)
                    ?? throw new NotFoundException(nameof(Booking), bookingId);

                var now = timeProvider.GetUtcNow();

                // The booking may have been cancelled, expired or paid for while the provider was called.
                EnsurePayable(locked, now);

                // A concurrent start that got the lock first already saved a Pending payment.
                var existing = await payments.GetPendingForBookingAsync(bookingId, txCt);
                if (existing is not null)
                {
                    result = existing;
                    return;
                }

                var payment = Payment.Create(
                    locked.Id, provider.Name, created.ProviderPaymentId, created.CheckoutUrl, amountEur, now);

                // Kept as a safety net: every insert of a Pending payment holds the room lock, so this should not conflict.
                result = await payments.TryAddPendingAsync(payment, txCt)
                    ? payment
                    : await payments.GetPendingForBookingAsync(bookingId, txCt)
                      ?? throw new InvalidOperationException($"Pending payment for booking {bookingId} was not found after a conflict.");
            }, ct);
        }
        catch (Exception ex)
        {
            // Whatever failed (a state check, the 503 lock timeout, a database error), the payment created at the
            // provider was not saved.
            LogOrphanedProviderPayment(provider.Name, created.ProviderPaymentId, bookingId, ex.Message);
            throw;
        }

        // Another start saved its payment first, so the one created by this call was not saved.
        if (result!.ProviderPaymentId != created.ProviderPaymentId)
            LogOrphanedProviderPayment(provider.Name, created.ProviderPaymentId, bookingId, "another payment was started first");

        return result;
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
    // Answers 200 for every notification it has handled or already handled, so the provider stops retrying.
    public async Task HandleNotificationAsync(
        string providerName, string rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken ct = default)
    {
        var provider = providers.Get(providerName);
        var notification = provider.ParseAndVerify(rawBody, headers);

        // Read without a lock only to find the room to lock.
        var payment = await payments.GetByProviderPaymentIdAsync(provider.Name, notification.ProviderPaymentId, ct)
            ?? throw new NotFoundException(nameof(Payment), notification.ProviderPaymentId);

        var roomId = (await bookings.GetByIdAsync(payment.BookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), payment.BookingId)).RoomId;

        try
        {
            await unitOfWork.ExecuteInTransactionAsync(
                txCt => ApplyNotificationAsync(payment.Id, payment.BookingId, roomId, notification, txCt), ct);
        }
        catch (BookingConflictException ex) when (ex.Reason == BookingConflictReason.Overlap)
        {
            // Confirming hit the exclusion constraint: another booking holds the slot. The provider has taken the money,
            // so the payment needs a refund. This is not the provider's error, so it still gets 200.
            logger.LogWarning(ex,
                "Payment {PaymentId} succeeded, but the slot of booking {BookingId} is taken by another booking. Refund required.",
                payment.Id, payment.BookingId);

            await unitOfWork.ExecuteInTransactionAsync(
                txCt => ApplySlotTakenAsync(payment.Id, payment.BookingId, roomId, notification, txCt), ct);
        }
        catch (BookingConflictException ex) when (ex.Reason == BookingConflictReason.ConcurrentChange)
        {
            // Another request changed this payment or booking first. If that settled the payment, this
            // notification is a duplicate; if it is still Pending, fail so the provider retries.
            var current = await payments.GetByProviderPaymentIdAsync(provider.Name, notification.ProviderPaymentId, ct);
            if (current?.Status == PaymentStatus.Pending)
                throw;

            logger.LogInformation(ex,
                "Ignoring notification for payment {PaymentId}: a concurrent request already settled it as {Status}.",
                payment.Id, current?.Status);
        }
    }

    private async Task ApplyNotificationAsync(
        int paymentId, int bookingId, int roomId, PaymentNotification notification, CancellationToken ct)
    {
        _ = await roomLock.AcquireAsync(roomId, ct)
            ?? throw new NotFoundException(nameof(Room), roomId);

        var booking = await bookings.GetForUpdateAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);
        var payment = await payments.GetForUpdateAsync(paymentId, ct)
            ?? throw new NotFoundException(nameof(Payment), paymentId);

        var now = timeProvider.GetUtcNow();

        switch (payment.Status, notification.Outcome)
        {
            case (PaymentStatus.Pending, PaymentNotificationOutcome.Succeeded):
                ApplySuccess(payment, booking, notification.ProviderTransactionId, now);
                break;

            case (PaymentStatus.Pending, PaymentNotificationOutcome.Failed):
                payment.Fail(notification.ProviderTransactionId, now);
                if (booking.Status == BookingStatus.PendingPayment)
                    booking.FailPayment();
                break;

            // Money was taken although the payment can no longer confirm its booking: the booking was cancelled or
            // expired while checkout was open, or the provider reported a failure first and a success afterwards.
            case (PaymentStatus.Cancelled or PaymentStatus.Failed, PaymentNotificationOutcome.Succeeded):
                var previousStatus = payment.Status;
                payment.RequireRefund(notification.ProviderTransactionId, now);
                logger.LogWarning(
                    "Payment {PaymentId} succeeded although it was {PaymentStatus}; booking {BookingId} is {BookingStatus}. "
                    + "Refund required.",
                    payment.Id, previousStatus, booking.Id, booking.Status);
                break;

            case (_, PaymentNotificationOutcome.Succeeded or PaymentNotificationOutcome.Failed):
                // Providers retry webhooks, so a notification for a settled payment is a duplicate.
                logger.LogInformation(
                    "Ignoring notification for payment {PaymentId}: it is already {Status}.", payment.Id, payment.Status);
                return;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(notification), notification.Outcome, "Unknown payment notification outcome.");
        }

        // Payment and booking share one DbContext, so this saves both atomically.
        await payments.SaveChangesAsync(ct);
    }

    private async Task ApplySlotTakenAsync(
        int paymentId, int bookingId, int roomId, PaymentNotification notification, CancellationToken ct)
    {
        _ = await roomLock.AcquireAsync(roomId, ct)
            ?? throw new NotFoundException(nameof(Room), roomId);

        var booking = await bookings.GetForUpdateAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);
        var payment = await payments.GetForUpdateAsync(paymentId, ct)
            ?? throw new NotFoundException(nameof(Payment), paymentId);

        if (payment.Status != PaymentStatus.Pending)
            return;

        if (booking.Status == BookingStatus.PendingPayment)
            booking.ExpireBecauseSlotTaken();

        payment.RequireRefund(notification.ProviderTransactionId, timeProvider.GetUtcNow());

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

    private static void EnsurePayable(Booking booking, DateTimeOffset now)
    {
        if (booking.Status != BookingStatus.PendingPayment)
            throw new InvalidBookingStateException(booking.Id, booking.Status, BookingStatus.Confirmed);

        if (now >= booking.PaymentExpiresAt)
            throw new PaymentWindowExpiredException(booking.Id, booking.PaymentExpiresAt!.Value);
    }

    private void LogOrphanedProviderPayment(string provider, string providerPaymentId, int bookingId, string reason) =>
        logger.LogWarning(
            "Provider payment {Provider}/{ProviderPaymentId} for booking {BookingId} is orphaned: {Reason}. "
            + "It was created at the provider but not saved; it must not be completed.",
            provider, providerPaymentId, bookingId, reason);
}
