using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Authorization;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Domain.Options;
using Microsoft.Extensions.Options;

namespace MeetingRooms.Domain.Services;

public sealed class BookingService(
    IBookingRepository bookings,
    IPaymentRepository payments,
    IRoomRepository rooms,
    IRoomLock roomLock,
    IUnitOfWork unitOfWork,
    CurrencyConverter currencyConverter,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<BookingOptions> options) : IBookingService
{
    public async Task<Booking> GetByIdAsync(int bookingId, CancellationToken ct = default)
    {
        var booking = await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

        currentUser.EnsureOwnerOrAdmin(booking);

        return booking;
    }

    public async Task<Booking> CreateAsync(
        int roomId, string title, DateTimeOffset start, DateTimeOffset end,
        decimal? amount = null, string? currency = null, CancellationToken ct = default)
    {
        var room = await rooms.GetByIdAsync(roomId, ct)
            ?? throw new NotFoundException(nameof(Room), roomId);

        room.EnsureAvailableForBooking();

        if (room.IsPaid && (amount is null || string.IsNullOrWhiteSpace(currency)))
            throw new DomainValidationException("Amount and currency are required to book a paid room.");

        Booking.EnsureValidPeriod(start, end);
        var startUtc = start.ToUniversalTime();
        var endUtc = end.ToUniversalTime();

        // Fast path without a lock: an obvious conflict is rejected before the external rate call.
        // It decides nothing on its own; the check under the room lock below is the one that counts.
        if (await bookings.HasActiveOverlapAsync(roomId, startUtc, endUtc, timeProvider.GetUtcNow(), ct))
            throw new BookingConflictException(roomId, startUtc, endUtc);

        // The network call happens outside the transaction, so it never holds the room lock.
        var offeredAmount = room.IsPaid
            ? await currencyConverter.ConvertToEurAsync(amount!.Value, currency!, ct)
            : null;

        Booking? booking = null;

        await unitOfWork.ExecuteInTransactionAsync(async txCt =>
        {
            // Re-read under the lock: the room may have been deactivated or repriced since the first read.
            var lockedRoom = await roomLock.AcquireAsync(roomId, txCt)
                ?? throw new NotFoundException(nameof(Room), roomId);
            lockedRoom.EnsureAvailableForBooking();

            // Read after the lock: waiting for it may take long enough to cross a payment deadline.
            var now = timeProvider.GetUtcNow();

            // Stored statuses must reflect expiry before the insert, because the exclusion constraint cannot use now().
            await bookings.ExpireOverlappingPendingAsync(roomId, startUtc, endUtc, now, txCt);

            if (await bookings.HasActiveOverlapAsync(roomId, startUtc, endUtc, now, txCt))
                throw new BookingConflictException(roomId, startUtc, endUtc);

            // Booking.Create prices the booking from the locked room.
            booking = Booking.Create(
                lockedRoom, currentUser.UserId, title, start, end, now + options.Value.PaymentWindow, offeredAmount);

            await bookings.AddAsync(booking, txCt);
            await bookings.SaveChangesAsync(txCt);
        }, ct);

        return booking!;
    }

    public async Task<Booking> CancelAsync(int bookingId, CancellationToken ct = default)
    {
        // Read without a lock to find the room to lock, and to reject other users before they can hold that lock.
        var unlocked = await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

        currentUser.EnsureOwnerOrAdmin(unlocked);
        var roomId = unlocked.RoomId;

        Booking? cancelled = null;

        await unitOfWork.ExecuteInTransactionAsync(async txCt =>
        {
            // Same lock as creation and payment notifications, so a cancellation cannot interleave with a confirmation.
            _ = await roomLock.AcquireAsync(roomId, txCt)
                ?? throw new NotFoundException(nameof(Room), roomId);

            var booking = await bookings.GetForUpdateAsync(bookingId, txCt)
                ?? throw new NotFoundException(nameof(Booking), bookingId);

            // Repeated on the locked row, so the decision rests on the state that is actually changed.
            currentUser.EnsureOwnerOrAdmin(booking);

            var now = timeProvider.GetUtcNow();
            var wasConfirmed = booking.Status == BookingStatus.Confirmed;
            booking.Cancel(now);

            foreach (var payment in await payments.GetForBookingForUpdateAsync(bookingId, txCt))
            {
                // The money for a confirmed booking was taken and has to go back.
                if (wasConfirmed && payment.Status == PaymentStatus.Succeeded)
                    payment.RequireRefundForCancelledBooking();

                // A checkout still open at the provider: if it succeeds later, the webhook flags it for refund.
                else if (payment.Status == PaymentStatus.Pending)
                    payment.Cancel(now);
            }

            await bookings.SaveChangesAsync(txCt);
            cancelled = booking;
        }, ct);

        return cancelled!;
    }

    public async Task<IReadOnlyList<Booking>> GetScheduleAsync(int roomId, DateOnly date, CancellationToken ct = default)
    {
        if (!await rooms.ExistsAsync(roomId, ct))
            throw new NotFoundException(nameof(Room), roomId);

        var dayStart = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var dayEnd = dayStart.AddDays(1);

        var dayBookings = await bookings.GetConfirmedForRoomInRangeAsync(roomId, dayStart, dayEnd, ct);

        return dayBookings.OrderBy(b => b.Start).ToList();
    }
}
