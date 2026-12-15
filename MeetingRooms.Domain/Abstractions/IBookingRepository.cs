using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default);

    // Locks the booking row until the transaction ends and returns its current state as a fresh tracked instance;
    // an instance of it read earlier through this repository is no longer tracked. Take the room lock first.
    Task<Booking?> GetForUpdateAsync(int id, CancellationToken ct = default);

    // Active = Confirmed, or PendingPayment whose payment window has not expired at nowUtc.
    Task<bool> HasActiveOverlapAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default);

    // Moves PendingPayment bookings of the room whose payment window ended at or before nowUtc and that overlap
    // [start, end) to Expired, directly in the database. Call it while holding the room lock. Returns the number moved.
    Task<int> ExpireOverlappingPendingAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetConfirmedForRoomInRangeAsync(int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    Task AddAsync(Booking booking, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
