namespace MeetingRooms.Domain.Exceptions;

public sealed class RoomUnavailableException(int roomId)
    : Exception($"Room {roomId} is not available for booking.")
{
    public int RoomId { get; } = roomId;
}
