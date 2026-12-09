namespace MeetingRooms.Domain.Exceptions;

public sealed class BookingAlreadyCancelledException(int bookingId)
    : Exception($"Booking {bookingId} is already cancelled.")
{
    public int BookingId { get; } = bookingId;
}
