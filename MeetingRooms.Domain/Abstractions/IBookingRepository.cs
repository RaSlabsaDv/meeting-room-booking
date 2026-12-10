using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default);

    // Active = Confirmed, or PendingPayment whose payment window has not expired at nowUtc.
    Task<bool> HasActiveOverlapAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetConfirmedForRoomInRangeAsync(int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    Task AddAsync(Booking booking, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
