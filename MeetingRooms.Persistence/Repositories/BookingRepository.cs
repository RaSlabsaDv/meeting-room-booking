using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Repositories;

public sealed class BookingRepository(AppDbContext db) : IBookingRepository
{
    public Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default) =>
        db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct);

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
