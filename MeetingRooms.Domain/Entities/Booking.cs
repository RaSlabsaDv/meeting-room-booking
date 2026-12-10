using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Entities;

public sealed class Booking
{
    public int Id { get; private set; }
    public int RoomId { get; private set; }
    public int UserId { get; private set; }
    public string Title { get; private set; } = null!;
    public DateTimeOffset Start { get; private set; }
    public DateTimeOffset End { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    private Booking() { }

    private Booking(int roomId, int userId, string title, DateTimeOffset start, DateTimeOffset end)
    {
        RoomId = roomId;
        UserId = userId;
        Title = title;
        Start = start;
        End = end;
        Status = BookingStatus.Active;
    }

    public static Booking Create(int roomId, int userId, string title, DateTimeOffset start, DateTimeOffset end)
    {
        if (roomId <= 0)
            throw new DomainValidationException("Room id must be a positive number.");

        if (userId <= 0)
            throw new DomainValidationException("User id must be a positive number.");

        if (string.IsNullOrWhiteSpace(title))
            throw new DomainValidationException("Booking title is required.");

        if (end <= start)
            throw new DomainValidationException("Booking end must be strictly after its start.");

        return new Booking(roomId, userId, title.Trim(), start.ToUniversalTime(), end.ToUniversalTime());
    }

    public void Cancel(DateTimeOffset nowUtc)
    {
        if (Status == BookingStatus.Cancelled)
            throw new BookingAlreadyCancelledException(Id);

        Status = BookingStatus.Cancelled;
        CancelledAt = nowUtc.ToUniversalTime();
    }
}
