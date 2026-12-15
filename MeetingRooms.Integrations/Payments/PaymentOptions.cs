namespace MeetingRooms.Integrations.Payments;

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    public string DefaultProvider { get; init; } = null!;
}
