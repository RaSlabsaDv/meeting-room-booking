namespace MeetingRooms.Domain.Exceptions;

public enum BookingConflictReason
{
    // Another booking already holds part of the period.
    Overlap,

    // A concurrent request changed the same booking or payment first.
    ConcurrentChange
}

public sealed class BookingConflictException : Exception
{
    public BookingConflictException(int roomId, DateTimeOffset start, DateTimeOffset end, Exception? innerException = null)
        : base($"Room {roomId} is already booked for part of {start:O} – {end:O}.", innerException)
    {
        Reason = BookingConflictReason.Overlap;
    }

    // For conflicts the database detects when the booking's room and period are not at hand.
    public BookingConflictException(BookingConflictReason reason, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Reason = reason;
    }

    public BookingConflictReason Reason { get; }
}
