using MeetingRooms.Domain.Payments;

namespace MeetingRooms.Domain.Abstractions;

public interface IPaymentProvider
{
    string Name { get; }

    Task<CreatedProviderPayment> CreatePaymentAsync(
        int bookingId, decimal amountEur, string description, CancellationToken ct = default);

    PaymentNotification ParseAndVerify(string rawBody, IReadOnlyDictionary<string, string> headers);
}
