using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default);

    Task<bool> HasActiveOverlapAsync(int roomId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetActiveForRoomInRangeAsync(int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    Task AddAsync(Booking booking, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
