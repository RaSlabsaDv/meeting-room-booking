namespace MeetingRooms.Api.Contracts;

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt);
