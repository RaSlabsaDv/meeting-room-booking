using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IRoomRepository
{
    Task<IReadOnlyList<Room>> GetAllAsync(CancellationToken ct = default);

    Task<Room?> GetByIdAsync(int roomId, CancellationToken ct = default);

    Task<bool> ExistsAsync(int roomId, CancellationToken ct = default);

    // Active rooms with at least minCapacity seats, ordered by id.
    Task<IReadOnlyList<RoomCandidate>> GetSearchCandidatesAsync(int minCapacity, CancellationToken ct = default);
}
