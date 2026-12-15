using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IPaymentRepository
{
    Task<Payment?> GetByProviderPaymentIdAsync(string provider, string providerPaymentId, CancellationToken ct = default);

    Task<Payment?> GetPendingForBookingAsync(int bookingId, CancellationToken ct = default);

    Task AddAsync(Payment payment, CancellationToken ct = default);

    Task<bool> TryAddPendingAsync(Payment payment, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
