using MeetingRooms.Domain.Currencies;

namespace MeetingRooms.Domain.Abstractions;

public interface IExchangeRateProvider
{
    // Throws UnsupportedCurrencyException for a currency the provider does not know
    // and ExchangeRateUnavailableException when the provider cannot be reached.
    Task<ExchangeRate> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct = default);
}
