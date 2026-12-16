using MeetingRooms.Domain.Availability;

namespace MeetingRooms.Api.Contracts;

// TotalCount counts every matching slot; Results holds the first Limit of them in the order of Sort, and HasMore
// tells whether there were more. Alternatives is filled only when nothing matches.
public sealed record AvailabilityResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int DurationMinutes,
    int Participants,
    string Sort,
    int Limit,
    int TotalCount,
    bool HasMore,
    IReadOnlyList<AvailableSlotResponse> Results,
    IReadOnlyList<AlternativeSlotResponse> Alternatives)
{
    public static AvailabilityResponse FromResult(AvailabilitySearch search, AvailabilityResult result) => new(
        search.From,
        search.To,
        (int)search.Duration.TotalMinutes,
        search.Participants,
        AvailabilitySortNames.ToName(search.Sort),
        search.Limit,
        result.TotalCount,
        result.HasMore,
        result.Suggestions.Select(AvailableSlotResponse.FromSuggestion).ToList(),
        result.Alternatives.Select(AlternativeSlotResponse.FromAlternative).ToList());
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

// A result's fields plus why it is only an alternative: LaterTime, OverBudget or OtherLocation.
public sealed record AlternativeSlotResponse(
    int RoomId,
    string RoomName,
    int Capacity,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    int DurationMinutes,
    decimal CostEur,
    bool IsPaid,
    string Reason)
{
    public static AlternativeSlotResponse FromAlternative(AlternativeSuggestion a) => new(
        a.Slot.RoomId, a.Slot.RoomName, a.Slot.Capacity, a.Slot.Location, a.Slot.Start, a.Slot.End,
        (int)a.Slot.Duration.TotalMinutes, a.Slot.CostEur, a.Slot.IsPaid, a.Reason.ToString());
}
