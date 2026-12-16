using MeetingRooms.Domain.Availability;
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
    // [start, end) to Expired, and their Pending payments to Cancelled, directly in the database.
    // Call it while holding the room lock: it waits for rows other transactions hold, so every overdue booking
    // in the interval is expired before the caller's insert.
    Task<ExpirationResult> ExpireOverlappingPendingAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default);

    // The same for every room, without a room lock, for the background job: at most batchSize bookings per call,
    // so no statement holds many row locks. Bookings another transaction holds locked are skipped rather than
    // waited for, and expired by a later call; correctness never depends on this one.
    Task<ExpirationResult> ExpireOverduePendingAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken ct = default);

    // In one query for the rooms of both windows: the bookings that block a room at nowUtc (the same rule as
    // HasActiveOverlapAsync) and overlap its window's range, ordered by room and start. Two windows let rooms be read
    // over different ranges; either may have no rooms.
    Task<IReadOnlyList<RoomBusyInterval>> GetBlockingIntervalsAsync(
        BlockingWindow first, BlockingWindow second, DateTimeOffset nowUtc, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetConfirmedForRoomInRangeAsync(int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    Task AddAsync(Booking booking, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
