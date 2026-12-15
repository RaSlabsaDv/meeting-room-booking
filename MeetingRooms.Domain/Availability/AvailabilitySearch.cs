namespace MeetingRooms.Domain.Availability;

// What a user asks for: a meeting of Duration for Participants people somewhere in [From, To).
// Location matches exactly, ignoring case and surrounding spaces; MaxBudgetEur caps the full cost, inclusive.
public sealed record AvailabilitySearch(
    DateTimeOffset From,
    DateTimeOffset To,
    TimeSpan Duration,
    int Participants,
    string? Location = null,
    decimal? MaxBudgetEur = null);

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

// The suggestions, ordered by start and then room, and how many there were before the cap was applied.
public sealed record AvailabilityResult(IReadOnlyList<SlotSuggestion> Suggestions, int TotalCount);
