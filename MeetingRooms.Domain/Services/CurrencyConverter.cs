using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Currencies;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Services;

public sealed class CurrencyConverter(IExchangeRateProvider rates, TimeProvider timeProvider)
{
    public const string IdentityRateSource = "Identity";
    public const int RateDecimals = 6;

    public async Task<CurrencyConversion> ConvertToEurAsync(decimal amount, string currency, CancellationToken ct = default)
    {
        if (amount <= 0)
            throw new DomainValidationException("Amount must be greater than zero.");

        var code = CurrencyCodes.Normalize(currency);

        var rate = code == CurrencyCodes.Eur
            ? new ExchangeRate(code, CurrencyCodes.Eur, 1m, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime), IdentityRateSource)
            : await rates.GetRateAsync(code, CurrencyCodes.Eur, ct);

        // Rounded to the stored precision first, so OriginalAmount * ExchangeRate reproduces AmountEur.
        var storedRate = Math.Round(rate.Rate, RateDecimals, MidpointRounding.AwayFromZero);
        var amountEur = Math.Round(amount * storedRate, 2, MidpointRounding.AwayFromZero);

        return new CurrencyConversion(amount, code, amountEur, storedRate, rate.Date, rate.Source);
    }
}
