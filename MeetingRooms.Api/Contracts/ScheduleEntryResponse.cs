using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Api.Contracts;

// The schedule is visible to every authenticated user, so it carries no owner, price or currency data.
public sealed record ScheduleEntryResponse(
    int Id,
    int RoomId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Status)
{
    public static ScheduleEntryResponse FromEntity(Booking booking) => new(
        booking.Id,
        booking.RoomId,
        booking.Title,
        booking.Start,
        booking.End,
        booking.Status.ToString());
}
