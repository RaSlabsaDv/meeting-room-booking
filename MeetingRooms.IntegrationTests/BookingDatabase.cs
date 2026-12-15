using MeetingRooms.Domain.Entities;
using MeetingRooms.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRooms.IntegrationTests;

// Reads the database directly, around the API, to check invariants the API cannot show.
public static class BookingDatabase
{
    // Pairs of bookings in the room on that day that hold the room at the same instant. Must always be 0.
    public static Task<int> CountActiveOverlapsAsync(this WebApplicationFactory<Program> factory, int roomId, DateOnly date)
    {
        var (dayStart, dayEnd) = Day(date);

        return factory.QueryAsync(db => db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM bookings a
            JOIN bookings b
              ON a."RoomId" = b."RoomId"
             AND a."Id" < b."Id"
             AND tstzrange(a."Start", a."End", '[)') && tstzrange(b."Start", b."End", '[)')
            WHERE a."RoomId" = {roomId}
              AND a."Status" IN ('Confirmed', 'PendingPayment')
              AND b."Status" IN ('Confirmed', 'PendingPayment')
              AND a."Start" < {dayEnd} AND a."End" > {dayStart}
            """).SingleAsync());
    }

    public static Task<int> CountActiveAsync(this WebApplicationFactory<Program> factory, int roomId, DateOnly date)
    {
        var (dayStart, dayEnd) = Day(date);

        return factory.QueryAsync(db => db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM bookings
            WHERE "RoomId" = {roomId}
              AND "Status" IN ('Confirmed', 'PendingPayment')
              AND "Start" < {dayEnd} AND "End" > {dayStart}
            """).SingleAsync());
    }

    public static Task<Booking> GetBookingAsync(this WebApplicationFactory<Program> factory, int bookingId) =>
        factory.QueryAsync(db => db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId));

    public static Task<List<Payment>> GetPaymentsAsync(this WebApplicationFactory<Program> factory, int bookingId) =>
        factory.QueryAsync(db => db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId).OrderBy(p => p.Id).ToListAsync());

    private static async Task<T> QueryAsync<T>(this WebApplicationFactory<Program> factory, Func<AppDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static (DateTimeOffset Start, DateTimeOffset End) Day(DateOnly date)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return (start, start.AddDays(1));
    }
}
