using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Currencies;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Integrations.ExchangeRates.Frankfurter;

// Frankfurter API v2 (https://frankfurter.dev): GET {BaseUrl}/rate/{base}/{quote} -> { date, base, quote, rate }.
// An unknown currency is answered with 422 (malformed code) or 404 (no such currency).
public sealed class FrankfurterExchangeRateProvider(HttpClient http) : IExchangeRateProvider
{
    public const string ProviderName = "Frankfurter";

    public async Task<ExchangeRate> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync(
                $"rate/{Uri.EscapeDataString(fromCurrency)}/{Uri.EscapeDataString(toCurrency)}", ct);

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
                throw new UnsupportedCurrencyException(fromCurrency, toCurrency);

            response.EnsureSuccessStatusCode();

            var body = await response.Content.ReadFromJsonAsync<RateResponse>(ct);
            if (body is not { Rate: > 0 })
                throw new ExchangeRateUnavailableException(fromCurrency, toCurrency);

            return new ExchangeRate(fromCurrency, toCurrency, body.Rate, body.Date, ProviderName);
        }
        // HttpClient.Timeout surfaces as TaskCanceledException while the caller's token is still alive.
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ExchangeRateUnavailableException(fromCurrency, toCurrency, ex);
        }
    }

    private sealed record RateResponse(DateOnly Date, decimal Rate);
}
