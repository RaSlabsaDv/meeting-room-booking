namespace MeetingRooms.Integrations.ExchangeRates;

public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    public string Provider { get; init; } = null!;
}
