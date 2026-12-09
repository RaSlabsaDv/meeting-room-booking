using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IRoomService
{
    Task<IReadOnlyList<Room>> GetAllAsync(CancellationToken ct);
}
