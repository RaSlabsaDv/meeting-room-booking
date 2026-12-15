using MeetingRooms.Domain.Availability;

namespace MeetingRooms.Api.Contracts;

public sealed record AvailabilityResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int DurationMinutes,
    int Participants,
    int TotalCount,
    IReadOnlyList<AvailableSlotResponse> Results)
{
    public static AvailabilityResponse FromResult(AvailabilitySearch search, AvailabilityResult result) => new(
        search.From,
        search.To,
        (int)search.Duration.TotalMinutes,
        search.Participants,
        result.TotalCount,
        result.Suggestions.Select(AvailableSlotResponse.FromSuggestion).ToList());
}

// Visible to every authenticated user, so it carries room data only: nothing about who booked what.
public sealed record AvailableSlotResponse(
    int RoomId,
    string RoomName,
    int Capacity,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    int DurationMinutes,
    decimal CostEur,
    bool IsPaid)
{
    public static AvailableSlotResponse FromSuggestion(SlotSuggestion s) => new(
        s.RoomId, s.RoomName, s.Capacity, s.Location, s.Start, s.End, (int)s.Duration.TotalMinutes, s.CostEur, s.IsPaid);
}
