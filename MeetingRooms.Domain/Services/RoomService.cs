using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Services;

public sealed class RoomService(IRoomRepository rooms) : IRoomService
{
    public Task<IReadOnlyList<Room>> GetAllAsync(CancellationToken ct) =>
        rooms.GetAllAsync(ct);
}
