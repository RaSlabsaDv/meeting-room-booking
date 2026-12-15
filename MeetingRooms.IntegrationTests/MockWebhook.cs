using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MeetingRooms.IntegrationTests;

// Builds mock provider webhooks independently of MockPaymentProvider, so the tests check the wire contract.
public static class MockWebhook
{
    public const string Url = "/api/payments/webhooks/mock";
    public const string SignatureHeader = "X-Mock-Signature";
    public const string SecretKey = "Payments:Mock:Secret";

    public static string Body(string providerPaymentId, string status, string transactionId = "tx_1") =>
        JsonSerializer.Serialize(new { providerPaymentId, transactionId, status });

    public static string Sign(string rawBody, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(rawBody)));

    public static HttpRequestMessage Request(string rawBody, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new StringContent(rawBody, Encoding.UTF8, "application/json")
        };

        if (signature is not null)
            request.Headers.Add(SignatureHeader, signature);

        return request;
    }
}
