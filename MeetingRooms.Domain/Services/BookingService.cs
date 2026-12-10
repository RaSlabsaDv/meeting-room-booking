using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Domain.Options;
using Microsoft.Extensions.Options;

namespace MeetingRooms.Domain.Services;

public sealed class BookingService(
    IBookingRepository bookings,
    IRoomRepository rooms,
    CurrencyConverter currencyConverter,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<BookingOptions> options) : IBookingService
{
    public async Task<Booking> GetByIdAsync(int bookingId, CancellationToken ct = default) =>
        await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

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
        var now = timeProvider.GetUtcNow();

        // The cheap database check goes before the external rate call.
        if (await bookings.HasActiveOverlapAsync(roomId, start.ToUniversalTime(), end.ToUniversalTime(), now, ct))
            throw new BookingConflictException(roomId, start.ToUniversalTime(), end.ToUniversalTime());

        var offeredAmount = room.IsPaid
            ? await currencyConverter.ConvertToEurAsync(amount!.Value, currency!, ct)
            : null;

        var booking = Booking.Create(
            room, currentUser.UserId, title, start, end, now + options.Value.PaymentWindow, offeredAmount);

        await bookings.AddAsync(booking, ct);
        await bookings.SaveChangesAsync(ct);

        return booking;
    }

    public async Task<Booking> CancelAsync(int bookingId, CancellationToken ct = default)
    {
        var booking = await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

        if (booking.UserId != currentUser.UserId && !currentUser.IsAdmin)
            throw new ForbiddenException($"Booking {bookingId} can be cancelled only by its owner or an admin.");

        booking.Cancel(timeProvider.GetUtcNow());
        await bookings.SaveChangesAsync(ct);

        return booking;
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
