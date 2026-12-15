namespace MeetingRooms.Domain.Payments;

public sealed record PaymentNotification(
    string ProviderPaymentId,
    PaymentNotificationOutcome Outcome,
    string? ProviderTransactionId);

public enum PaymentNotificationOutcome
{
    Succeeded,
    Failed
}
