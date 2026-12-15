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

    public async Task<Payment?> GetForUpdateAsync(int id, CancellationToken ct = default)
    {
        RowLocks.EnsureInTransaction(db);
        Detach(db.Payments.Local.Where(p => p.Id == id));

        var rows = await db.Payments
            .FromSql($"""SELECT *, xmin FROM payments WHERE "Id" = {id} FOR NO KEY UPDATE""")
            .ToListAsync(ct);

        return rows.SingleOrDefault();
    }

    public async Task<IReadOnlyList<Payment>> GetForBookingForUpdateAsync(int bookingId, CancellationToken ct = default)
    {
        RowLocks.EnsureInTransaction(db);
        Detach(db.Payments.Local.Where(p => p.BookingId == bookingId));

        // Locked in Id order, so two transactions locking the same payments cannot deadlock.
        return await db.Payments
            .FromSql($"""SELECT *, xmin FROM payments WHERE "BookingId" = {bookingId} ORDER BY "Id" FOR NO KEY UPDATE""")
            .ToListAsync(ct);
    }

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

    // A tracking query would return already tracked instances with their stale values, so drop them first.
    private void Detach(IEnumerable<Payment> tracked)
    {
        foreach (var payment in tracked.ToList())
            db.Entry(payment).State = EntityState.Detached;
    }
}
