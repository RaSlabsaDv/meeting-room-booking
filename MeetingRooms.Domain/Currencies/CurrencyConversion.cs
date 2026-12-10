namespace MeetingRooms.Domain.Currencies;

public sealed record CurrencyConversion(
    decimal OriginalAmount,
    string OriginalCurrency,
    decimal AmountEur,
    decimal Rate,
    DateOnly RateDate,
    string RateSource);
