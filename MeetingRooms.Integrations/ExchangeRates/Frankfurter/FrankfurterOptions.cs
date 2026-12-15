namespace MeetingRooms.Integrations.ExchangeRates.Frankfurter;

public sealed class FrankfurterOptions
{
    public const string SectionName = $"{ExchangeRateOptions.SectionName}:{FrankfurterExchangeRateProvider.ProviderName}";

    public string BaseUrl { get; init; } = null!;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);
}
