using MeetingRooms.Domain.Enums;

namespace MeetingRooms.Domain.Exceptions;

public sealed class InvalidBookingStateException(int bookingId, BookingStatus from, BookingStatus to)
    : Exception($"Booking {bookingId} cannot move from {from} to {to}.")
{
    public int BookingId { get; } = bookingId;
    public BookingStatus From { get; } = from;
    public BookingStatus To { get; } = to;
}
