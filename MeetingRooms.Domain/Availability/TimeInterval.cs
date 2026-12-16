namespace MeetingRooms.Domain.Availability;

// A half-open period [Start, End): it contains Start but not End, so intervals that touch do not overlap.
public readonly record struct TimeInterval(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Duration => End - Start;
}
