using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Api.Contracts;

public sealed record RoomResponse(
    int Id,
    string Name,
    int Capacity,
    string? Location,
    bool IsActive,
    decimal? PricePerHourEur,
    bool IsPaid)
{
    public static RoomResponse FromEntity(Room room) => new(
        room.Id,
        room.Name,
        room.Capacity,
        room.Location,
        room.IsActive,
        room.PricePerHourEur,
        room.IsPaid);
}
