namespace MeetingRooms.Domain.Availability;

// Rooms whose blocking bookings are read over [From, To).
public sealed record BlockingWindow(IReadOnlyCollection<int> RoomIds, DateTimeOffset From, DateTimeOffset To);
