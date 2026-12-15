namespace MeetingRooms.Integrations.Payments.Mock;

public sealed class MockPaymentOptions
{
    public const string SectionName = $"{PaymentOptions.SectionName}:{MockPaymentProvider.ProviderName}";

    public string CheckoutBaseUrl { get; init; } = null!;
    public string Secret { get; init; } = null!;
}
