using MeetingRooms.Domain.Enums;

namespace MeetingRooms.Domain.Exceptions;

public sealed class InvalidPaymentStateException(int paymentId, PaymentStatus from, PaymentStatus to)
    : Exception($"Payment {paymentId} cannot move from {from} to {to}.")
{
    public int PaymentId { get; } = paymentId;
    public PaymentStatus From { get; } = from;
    public PaymentStatus To { get; } = to;
}
