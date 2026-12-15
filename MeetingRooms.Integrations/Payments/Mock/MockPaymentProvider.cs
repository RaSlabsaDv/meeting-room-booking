using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Domain.Payments;
using Microsoft.Extensions.Configuration;

namespace MeetingRooms.Integrations.Payments.Mock;

// A fake provider for development and tests. Webhook bodies are signed with HMAC-SHA256 over the raw body.
[PaymentProvider(ProviderName)]
public sealed class MockPaymentProvider : IPaymentProvider
{
    public const string ProviderName = "Mock";
    public const string SignatureHeader = "X-Mock-Signature";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly MockPaymentOptions _options;
    private readonly byte[] _secret;

    public MockPaymentProvider(IConfiguration configuration)
    {
        _options = configuration.GetSection(MockPaymentOptions.SectionName).Get<MockPaymentOptions>()
            ?? throw new InvalidOperationException($"Configuration section '{MockPaymentOptions.SectionName}' is missing.");

        if (string.IsNullOrWhiteSpace(_options.CheckoutBaseUrl))
            throw new InvalidOperationException($"'{MockPaymentOptions.SectionName}:CheckoutBaseUrl' is not configured.");

        if (string.IsNullOrWhiteSpace(_options.Secret))
            throw new InvalidOperationException($"'{MockPaymentOptions.SectionName}:Secret' is not configured.");

        _secret = Encoding.UTF8.GetBytes(_options.Secret);
    }

    public string Name => ProviderName;

    public Task<CreatedProviderPayment> CreatePaymentAsync(
        int bookingId, decimal amountEur, string description, CancellationToken ct = default)
    {
        var providerPaymentId = $"mock_{Guid.NewGuid():N}";
        var checkoutUrl = $"{_options.CheckoutBaseUrl.TrimEnd('/')}/{providerPaymentId}";

        return Task.FromResult(new CreatedProviderPayment(providerPaymentId, checkoutUrl));
    }

    public PaymentNotification ParseAndVerify(string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        var signature = headers
            .FirstOrDefault(h => string.Equals(h.Key, SignatureHeader, StringComparison.OrdinalIgnoreCase))
            .Value;

        if (string.IsNullOrEmpty(signature) || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Sign(rawBody)), Encoding.ASCII.GetBytes(signature)))
            throw new InvalidPaymentSignatureException(ProviderName);

        var body = Deserialize(rawBody);

        var outcome = body.Status switch
        {
            "succeeded" => PaymentNotificationOutcome.Succeeded,
            "failed" => PaymentNotificationOutcome.Failed,
            _ => throw new DomainValidationException($"Unknown mock payment status '{body.Status}'.")
        };

        return new PaymentNotification(body.ProviderPaymentId, outcome, body.TransactionId);
    }

    // Builds the body and signature the mock provider would send; used by the development-only "complete" endpoint.
    public (string RawBody, string Signature) CreateSignedNotification(
        string providerPaymentId, PaymentNotificationOutcome outcome)
    {
        var status = outcome == PaymentNotificationOutcome.Succeeded ? "succeeded" : "failed";
        var rawBody = JsonSerializer.Serialize(
            new MockNotificationBody(providerPaymentId, $"mock_tx_{Guid.NewGuid():N}", status), JsonOptions);

        return (rawBody, Sign(rawBody));
    }

    private string Sign(string rawBody) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(rawBody)));

    private static MockNotificationBody Deserialize(string rawBody)
    {
        MockNotificationBody? body;
        try
        {
            body = JsonSerializer.Deserialize<MockNotificationBody>(rawBody, JsonOptions);
        }
        catch (JsonException)
        {
            body = null;
        }

        if (body is null || string.IsNullOrWhiteSpace(body.ProviderPaymentId) || string.IsNullOrWhiteSpace(body.Status))
            throw new DomainValidationException("Mock payment notification body is malformed.");

        return body;
    }

    private sealed record MockNotificationBody(string ProviderPaymentId, string? TransactionId, string Status);
}
