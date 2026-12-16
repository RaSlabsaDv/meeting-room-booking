namespace MeetingRooms.Domain.Availability;

// What a user asks for: a meeting of Duration for Participants people somewhere in [From, To).
// Location matches exactly, ignoring case and surrounding spaces; MaxBudgetEur caps the full cost, inclusive.
public sealed record AvailabilitySearch(
    DateTimeOffset From,
    DateTimeOffset To,
    TimeSpan Duration,
    int Participants,
    string? Location = null,
    decimal? MaxBudgetEur = null,
    AvailabilitySort Sort = AvailabilitySort.Time,
    int Limit = AvailabilitySearch.DefaultLimit)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
}

// One concrete room and time at which the meeting fits. CostEur is the full price a booking of this slot is charged.
public sealed record SlotSuggestion(
    int RoomId,
    string RoomName,
    int Capacity,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    TimeSpan Duration,
    decimal CostEur,
    bool IsPaid);

// A slot that does not meet the whole request, offered only when nothing does, and why.
public sealed record AlternativeSuggestion(SlotSuggestion Slot, AlternativeReason Reason);

// The first Limit suggestions in the requested order, how many there are in all, and alternatives when there are
// no suggestions at all.
public sealed record AvailabilityResult(
    IReadOnlyList<SlotSuggestion> Suggestions,
    int TotalCount,
    IReadOnlyList<AlternativeSuggestion> Alternatives)
{
    public bool HasMore => TotalCount > Suggestions.Count;
}
