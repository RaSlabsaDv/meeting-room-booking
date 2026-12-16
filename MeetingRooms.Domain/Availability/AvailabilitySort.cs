namespace MeetingRooms.Domain.Availability;

// How suggestions are ordered. Surplus is the number of seats left over: capacity - participants.
// Every order ends with the room id, so it is total and repeatable.
public enum AvailabilitySort
{
    // Start, then cost, then surplus.
    Time,

    // Cost, then start, then surplus.
    Cost,

    // Surplus (the closest fit first), then start, then cost.
    CapacityFit
}

// Why a slot is offered as an alternative instead of a result.
public enum AlternativeReason
{
    // It fits every constraint, but starts in the 7 days after the requested range.
    LaterTime,

    // It is inside the range and the location, but costs up to 20% more than the budget.
    OverBudget,

    // It is inside the range and the budget, but in another location (or a room without one).
    OtherLocation
}
