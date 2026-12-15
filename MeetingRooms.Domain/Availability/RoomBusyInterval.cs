namespace MeetingRooms.Domain.Availability;

// The period [Start, End) of one booking that blocks its room.
public readonly record struct RoomBusyInterval(int RoomId, DateTimeOffset Start, DateTimeOffset End);
