namespace MeetingRooms.Domain.Exceptions;

public sealed class PaymentWindowExpiredException(int bookingId, DateTimeOffset paymentExpiresAt)
    : Exception($"Payment window for booking {bookingId} expired at {paymentExpiresAt:O}.")
{
    public int BookingId { get; } = bookingId;
    public DateTimeOffset PaymentExpiresAt { get; } = paymentExpiresAt;
}
