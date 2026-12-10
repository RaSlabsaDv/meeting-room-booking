using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Currencies;

public static class CurrencyCodes
{
    public const string Eur = "EUR";

    // Returns the ISO 4217-style upper-case code; whether a provider supports it is checked by the provider.
    public static string Normalize(string currency)
    {
        var code = currency.Trim().ToUpperInvariant();

        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
            throw new DomainValidationException($"Currency '{currency}' must be a 3-letter code.");

        return code;
    }
}
