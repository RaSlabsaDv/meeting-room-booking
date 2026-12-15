namespace MeetingRooms.Api.Contracts;

public sealed record CreateBookingRequest(
    int RoomId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    decimal? Amount = null,
    string? Currency = null);
