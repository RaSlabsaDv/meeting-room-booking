namespace MeetingRooms.Domain.Exceptions;

public sealed class BookingConflictException : Exception
{
    public BookingConflictException(int roomId, DateTimeOffset start, DateTimeOffset end, Exception? innerException = null)
        : base($"Room {roomId} is already booked for part of {start:O} – {end:O}.", innerException)
    {
    }

    // For conflicts the database detects when the booking's room and period are not at hand.
    public BookingConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
