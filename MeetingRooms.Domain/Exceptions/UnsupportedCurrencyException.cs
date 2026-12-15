namespace MeetingRooms.Domain.Exceptions;

// The provider does not know one of the currencies, so retrying will not help (unlike ExchangeRateUnavailableException).
public sealed class UnsupportedCurrencyException(string fromCurrency, string toCurrency)
    : Exception($"No exchange rate for {fromCurrency}->{toCurrency}: the currency is not supported.")
{
    public string FromCurrency { get; } = fromCurrency;
    public string ToCurrency { get; } = toCurrency;
}
