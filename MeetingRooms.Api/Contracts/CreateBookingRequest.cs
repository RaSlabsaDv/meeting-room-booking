namespace MeetingRooms.Api.Contracts;

public sealed record CreateBookingRequest(
    int RoomId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End);
