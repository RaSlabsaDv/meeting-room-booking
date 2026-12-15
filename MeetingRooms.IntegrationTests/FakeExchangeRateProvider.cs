using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Currencies;

namespace MeetingRooms.IntegrationTests;

// Returns a fixed rate (or throws Error) and records every call, so tests never reach a real rate API.
public sealed class FakeExchangeRateProvider(decimal rate = 1m) : IExchangeRateProvider
{
    public const string SourceName = "Fake";
    public static readonly DateOnly RateDate = new(2030, 1, 1);

    private int _calls;

    public Exception? Error { get; init; }
    public int Calls => _calls;

    public Task<ExchangeRate> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);

        return Error is null
            ? Task.FromResult(new ExchangeRate(fromCurrency, toCurrency, rate, RateDate, SourceName))
            : Task.FromException<ExchangeRate>(Error);
    }
}
