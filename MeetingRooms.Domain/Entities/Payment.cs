using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Entities;

public sealed class Payment
{
    public int Id { get; private set; }
    public int BookingId { get; private set; }
    public string Provider { get; private set; } = null!;
    public string ProviderPaymentId { get; private set; } = null!;
    public string CheckoutUrl { get; private set; } = null!;
    public decimal AmountEur { get; private set; }
    public PaymentStatus Status { get; private set; }
    public string? ProviderTransactionId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    private Payment() { }

    private Payment(
        int bookingId, string provider, string providerPaymentId, string checkoutUrl, decimal amountEur, DateTimeOffset createdAt)
    {
        BookingId = bookingId;
        Provider = provider;
        ProviderPaymentId = providerPaymentId;
        CheckoutUrl = checkoutUrl;
        AmountEur = amountEur;
        Status = PaymentStatus.Pending;
        CreatedAt = createdAt;
    }

    public static Payment Create(
        int bookingId, string provider, string providerPaymentId, string checkoutUrl, decimal amountEur, DateTimeOffset nowUtc)
    {
        if (bookingId <= 0)
            throw new DomainValidationException("Booking id must be a positive number.");

        if (string.IsNullOrWhiteSpace(provider))
            throw new DomainValidationException("Payment provider is required.");

        if (string.IsNullOrWhiteSpace(providerPaymentId))
            throw new DomainValidationException("Provider payment id is required.");

        if (string.IsNullOrWhiteSpace(checkoutUrl))
            throw new DomainValidationException("Checkout URL is required.");

        if (amountEur <= 0)
            throw new DomainValidationException("Payment amount must be greater than zero.");

        return new Payment(
            bookingId, provider.Trim(), providerPaymentId.Trim(), checkoutUrl.Trim(), amountEur, nowUtc.ToUniversalTime());
    }

    public void Succeed(string? providerTransactionId, DateTimeOffset nowUtc) =>
        Complete(PaymentStatus.Succeeded, providerTransactionId, nowUtc);

    public void Fail(string? providerTransactionId, DateTimeOffset nowUtc) =>
        Complete(PaymentStatus.Failed, providerTransactionId, nowUtc);

    // The provider took the money, but the booking can no longer be confirmed (e.g. the payment window expired).
    public void RequireRefund(string? providerTransactionId, DateTimeOffset nowUtc) =>
        Complete(PaymentStatus.RefundRequired, providerTransactionId, nowUtc);

    private void Complete(PaymentStatus to, string? providerTransactionId, DateTimeOffset nowUtc)
    {
        if (Status != PaymentStatus.Pending)
            throw new InvalidPaymentStateException(Id, Status, to);

        Status = to;
        ProviderTransactionId = string.IsNullOrWhiteSpace(providerTransactionId) ? null : providerTransactionId.Trim();
        CompletedAt = nowUtc.ToUniversalTime();
    }
}
