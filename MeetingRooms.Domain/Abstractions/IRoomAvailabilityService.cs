using MeetingRooms.Domain.Availability;

namespace MeetingRooms.Domain.Abstractions;

public interface IRoomAvailabilityService
{
    // Read-only and advisory: a slot found here can be taken before it is booked, and booking it may then give 409.
    Task<AvailabilityResult> SearchAsync(AvailabilitySearch search, CancellationToken ct = default);
}
