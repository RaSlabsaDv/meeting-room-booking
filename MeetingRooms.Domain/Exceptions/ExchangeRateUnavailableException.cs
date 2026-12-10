namespace MeetingRooms.Domain.Exceptions;

public sealed class ExchangeRateUnavailableException(string fromCurrency, string toCurrency, Exception? innerException = null)
    : Exception($"Exchange rate {fromCurrency}->{toCurrency} is temporarily unavailable.", innerException)
{
    public string FromCurrency { get; } = fromCurrency;
    public string ToCurrency { get; } = toCurrency;
}
