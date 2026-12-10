namespace MeetingRooms.Domain.Exceptions;

// Thrown by IPaymentProvider.ParseAndVerify when a webhook body is not signed by the provider.
public sealed class InvalidPaymentSignatureException(string provider)
    : Exception($"Payment notification signature from provider '{provider}' is invalid.")
{
    public string Provider { get; } = provider;
}
