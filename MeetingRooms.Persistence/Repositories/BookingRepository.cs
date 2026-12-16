using System.Linq.Expressions;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Repositories;

public sealed class BookingRepository(AppDbContext db) : IBookingRepository
{
    // Statuses as stored by the string value converters.
    private static readonly string PendingPayment = nameof(BookingStatus.PendingPayment);
    private static readonly string Expired = nameof(BookingStatus.Expired);
    private static readonly string PaymentPending = nameof(PaymentStatus.Pending);
    private static readonly string PaymentCancelled = nameof(PaymentStatus.Cancelled);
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

    // The one rule for whether a booking holds its slot at nowUtc, shared by every query that needs it:
    // Confirmed, or PendingPayment whose payment window has not ended yet.
    private static Expression<Func<Booking, bool>> BlocksAt(DateTimeOffset nowUtc) =>
        b => b.Status == BookingStatus.Confirmed ||
             (b.Status == BookingStatus.PendingPayment && b.PaymentExpiresAt > nowUtc);

    public Task<bool> HasActiveOverlapAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default) =>
        db.Bookings
            .Where(BlocksAt(nowUtc))
            .AnyAsync(b => b.RoomId == roomId && b.Start < end && start < b.End, ct);

    // RoomId = ANY(@ids): one array parameter per window, so the SQL is the same for any number of rooms, and an
    // empty window simply matches nothing.
    public async Task<IReadOnlyList<RoomBusyInterval>> GetBlockingIntervalsAsync(
        BlockingWindow first, BlockingWindow second, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        var (firstIds, firstFrom, firstTo) = (first.RoomIds.ToArray(), first.From, first.To);
        var (secondIds, secondFrom, secondTo) = (second.RoomIds.ToArray(), second.From, second.To);

        return await db.Bookings
            .AsNoTracking()
            .Where(BlocksAt(nowUtc))
            .Where(b => (firstIds.Contains(b.RoomId) && b.Start < firstTo && firstFrom < b.End)
                        || (secondIds.Contains(b.RoomId) && b.Start < secondTo && secondFrom < b.End))
            .OrderBy(b => b.RoomId)
            .ThenBy(b => b.Start)
            .Select(b => new RoomBusyInterval(b.RoomId, b.Start, b.End))
            .ToListAsync(ct);
    }

    // Both expiration queries bypass the change tracker: a Booking or Payment already tracked by this context keeps
    // its old Status. Each is one statement, so a booking and its payments change together. Rows are locked in
    // the order used everywhere: booking, then payment.
    // The data-modifying CTEs must stay at the top level, so the results are read with ToListAsync, not composed.

    public async Task<ExpirationResult> ExpireOverlappingPendingAsync(
        int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        // Under Read Committed, a row another transaction holds is waited for and its WHERE clause re-checked,
        // so a booking confirmed in the meantime is left alone.
        var rows = await db.Database.SqlQuery<ExpirationRow>($"""
            WITH expired AS (
                UPDATE bookings SET "Status" = {Expired}
                WHERE "RoomId" = {roomId}
                  AND "Status" = {PendingPayment}
                  AND "PaymentExpiresAt" <= {nowUtc}
                  AND "Start" < {end} AND {start} < "End"
                RETURNING "Id"),
            cancelled AS (
                UPDATE payments SET "Status" = {PaymentCancelled}, "CompletedAt" = {nowUtc}
                WHERE "Status" = {PaymentPending} AND "BookingId" IN (SELECT "Id" FROM expired)
                RETURNING "Id")
            SELECT (SELECT count(*)::int FROM expired) AS "ExpiredBookings",
                   (SELECT count(*)::int FROM cancelled) AS "CancelledPayments"
            """).ToListAsync(ct);

        return rows.Single().ToResult();
    }

    public async Task<ExpirationResult> ExpireOverduePendingAsync(
        DateTimeOffset nowUtc, int batchSize, CancellationToken ct = default)
    {
        // SKIP LOCKED: the job never waits for a booking row. Waiting would risk a deadlock with an expiration under a
        // room lock that locks the same rows in another order, and the victim could be a user's request. Rows locked
        // with SKIP LOCKED are the latest committed versions, re-checked against the WHERE clause.
        var rows = await db.Database.SqlQuery<ExpirationRow>($"""
            WITH due AS (
                SELECT "Id" FROM bookings
                WHERE "Status" = {PendingPayment} AND "PaymentExpiresAt" <= {nowUtc}
                ORDER BY "Id"
                LIMIT {batchSize}
                FOR NO KEY UPDATE SKIP LOCKED),
            expired AS (
                UPDATE bookings b SET "Status" = {Expired}
                FROM due
                WHERE b."Id" = due."Id"
                RETURNING b."Id"),
            cancelled AS (
                UPDATE payments SET "Status" = {PaymentCancelled}, "CompletedAt" = {nowUtc}
                WHERE "Status" = {PaymentPending} AND "BookingId" IN (SELECT "Id" FROM expired)
                RETURNING "Id")
            SELECT (SELECT count(*)::int FROM expired) AS "ExpiredBookings",
                   (SELECT count(*)::int FROM cancelled) AS "CancelledPayments"
            """).ToListAsync(ct);

        return rows.Single().ToResult();
    }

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

internal sealed class ExpirationRow
{
    public int ExpiredBookings { get; init; }
    public int CancelledPayments { get; init; }

    public ExpirationResult ToResult() => new(ExpiredBookings, CancelledPayments);
}
