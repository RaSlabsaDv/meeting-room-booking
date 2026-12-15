using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IPaymentRepository
{
    Task<Payment?> GetByProviderPaymentIdAsync(string provider, string providerPaymentId, CancellationToken ct = default);

    Task<Payment?> GetPendingForBookingAsync(int bookingId, CancellationToken ct = default);

    // Lock the rows until the transaction ends and return their current state as fresh tracked instances;
    // instances read earlier are no longer tracked. Take the room lock, then the booking's, first.
    Task<Payment?> GetForUpdateAsync(int id, CancellationToken ct = default);

    Task<IReadOnlyList<Payment>> GetForBookingForUpdateAsync(int bookingId, CancellationToken ct = default);

    Task AddAsync(Payment payment, CancellationToken ct = default);

    Task<bool> TryAddPendingAsync(Payment payment, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
