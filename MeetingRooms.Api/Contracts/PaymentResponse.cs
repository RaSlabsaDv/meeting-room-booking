using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Api.Contracts;

public sealed record PaymentResponse(
    int PaymentId,
    string Provider,
    string ProviderPaymentId,
    string CheckoutUrl,
    decimal AmountEur,
    string Status)
{
    public static PaymentResponse FromEntity(Payment payment) => new(
        payment.Id,
        payment.Provider,
        payment.ProviderPaymentId,
        payment.CheckoutUrl,
        payment.AmountEur,
        payment.Status.ToString());
}
