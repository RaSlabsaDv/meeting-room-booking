namespace MeetingRooms.Domain.Payments;

public sealed record CreatedProviderPayment(
    string ProviderPaymentId,
    string CheckoutUrl);
