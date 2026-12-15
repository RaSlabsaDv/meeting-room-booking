using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Repositories;

public sealed class BookingRepository(AppDbContext db) : IBookingRepository
{
    public Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default) =>
        db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct);

    public async Task<Booking?> GetForUpdateAsync(int id, CancellationToken ct = default)
    {
        RowLocks.EnsureInTransaction(db);

        // A tracking query would return an already tracked instance with its stale values, so drop it first.
        foreach (var tracked in db.Bookings.Local.Where(b => b.Id == id).ToList())
            db.Entry(tracked).State = EntityState.Detached;

        // SELECT * does not include the xmin system column that backs the concurrency token.
        // ToListAsync keeps EF from wrapping the locking query in a subquery.
        var rows = await db.Bookings
            .FromSql($"""SELECT *, xmin FROM bookings WHERE "Id" = {id} FOR NO KEY UPDATE""")
            .ToListAsync(ct);

        return rows.SingleOrDefault();
    }

    public Task<bool> HasActiveOverlapAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default) =>
        db.Bookings.AnyAsync(b =>
            b.RoomId == roomId &&
            (b.Status == BookingStatus.Confirmed ||
             (b.Status == BookingStatus.PendingPayment && b.PaymentExpiresAt > nowUtc)) &&
            b.Start < end &&
            start < b.End,
            ct);

    // Bypasses the change tracker: any Booking already tracked by this context keeps its old Status.
    public Task<int> ExpireOverlappingPendingAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default) =>
        db.Bookings
            .Where(b =>
                b.RoomId == roomId &&
                b.Status == BookingStatus.PendingPayment &&
                b.PaymentExpiresAt <= nowUtc &&
                b.Start < end &&
                start < b.End)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, BookingStatus.Expired), ct);

    public async Task<IReadOnlyList<Booking>> GetConfirmedForRoomInRangeAsync(
        int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default) =>
        await db.Bookings
            .AsNoTracking()
            .Where(b =>
                b.RoomId == roomId &&
                b.Status == BookingStatus.Confirmed &&
                b.Start < to &&
                b.End > from)
            .OrderBy(b => b.Start)
            .ToListAsync(ct);

    public async Task AddAsync(Booking booking, CancellationToken ct = default) =>
        await db.Bookings.AddAsync(booking, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        db.SaveChangesAsync(ct);
}
