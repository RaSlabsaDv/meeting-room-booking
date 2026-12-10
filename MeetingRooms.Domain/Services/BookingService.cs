using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Services;

public sealed class BookingService(
    IBookingRepository bookings,
    IRoomRepository rooms,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IBookingService
{
    public async Task<Booking> GetByIdAsync(int bookingId, CancellationToken ct = default) =>
        await bookings.GetByIdAsync(bookingId, ct)
            ?? throw new NotFoundException(nameof(Booking), bookingId);

    public async Task<Booking> CreateAsync(
        int roomId, string title, DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        var booking = Booking.Create(roomId, currentUser.UserId, title, start, end);

        var room = await rooms.GetByIdAsync(roomId, ct)
            ?? throw new NotFoundException(nameof(Room), roomId);

        room.EnsureAvailableForBooking();

        if (await bookings.HasActiveOverlapAsync(roomId, booking.Start, booking.End, ct))
            throw new BookingConflictException(roomId, booking.Start, booking.End);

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

        var dayBookings = await bookings.GetActiveForRoomInRangeAsync(roomId, dayStart, dayEnd, ct);

        return dayBookings.OrderBy(b => b.Start).ToList();
    }
}
