using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MeetingRooms.Persistence.Repositories;

public sealed class PaymentRepository(AppDbContext db) : IPaymentRepository
{
    public Task<Payment?> GetByProviderPaymentIdAsync(
        string provider, string providerPaymentId, CancellationToken ct = default) =>
        db.Payments.FirstOrDefaultAsync(p => p.Provider == provider && p.ProviderPaymentId == providerPaymentId, ct);

    public Task<Payment?> GetPendingForBookingAsync(int bookingId, CancellationToken ct = default) =>
        db.Payments
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Pending, ct);

    public async Task AddAsync(Payment payment, CancellationToken ct = default) =>
        await db.Payments.AddAsync(payment, ct);

    public async Task<bool> TryAddPendingAsync(Payment payment, CancellationToken ct = default)
    {
        await db.Payments.AddAsync(payment, ct);

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PaymentConfiguration.PendingPerBookingIndexName
        })
        {
            // Stop tracking the rejected row, so a later SaveChanges does not try to insert it again.
            db.Entry(payment).State = EntityState.Detached;
            return false;
        }
    }

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        db.SaveChangesAsync(ct);
}
