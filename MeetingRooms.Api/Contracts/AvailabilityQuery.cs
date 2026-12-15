namespace MeetingRooms.Api.Contracts;

// Query parameters of GET /api/rooms/availability. From and To stay strings until validated, so a value without
// 'Z' or an explicit offset can be rejected instead of silently taking the server's time zone.
public sealed class AvailabilityQuery
{
    public string? From { get; init; }
    public string? To { get; init; }
    public int? DurationMinutes { get; init; }
    public int? Participants { get; init; }
    public string? Location { get; init; }
    public decimal? MaxBudgetEur { get; init; }
}
