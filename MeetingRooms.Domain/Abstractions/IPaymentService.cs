using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IPaymentService
{
    Task<Payment> StartPaymentAsync(int bookingId, CancellationToken ct = default);

    Task HandleNotificationAsync(
        string providerName, string rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken ct = default);
}
