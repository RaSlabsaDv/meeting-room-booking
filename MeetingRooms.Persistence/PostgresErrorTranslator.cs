using System.Diagnostics.CodeAnalysis;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;
using MeetingRooms.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MeetingRooms.Persistence;

// Turns PostgreSQL errors caused by concurrent requests into domain exceptions the API maps to HTTP statuses.
internal static class PostgresErrorTranslator
{
    public static bool TryTranslate(Exception exception, [NotNullWhen(true)] out Exception? translated)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            translated = new BookingConflictException(
                BookingConflictReason.ConcurrentChange,
                "The booking was changed by a concurrent request. Please retry.",
                exception);
            return true;
        }

        translated = FindPostgresException(exception) switch
        {
            // The exclusion constraint caught an overlap that the checks under the room lock should already have rejected.
            {
                SqlState: PostgresErrorCodes.ExclusionViolation,
                ConstraintName: BookingConfiguration.NoOverlapConstraintName
            } pg => BookingConflict(exception, pg),

            // lock_timeout expired while waiting for a row lock.
            { SqlState: PostgresErrorCodes.LockNotAvailable } pg =>
                new ServiceBusyException("The room is busy with other requests. Please retry.", pg),

            // Should not happen with one lock order everywhere; reported as a conflict if it does.
            { SqlState: PostgresErrorCodes.DeadlockDetected } pg =>
                new BookingConflictException(
                    BookingConflictReason.ConcurrentChange,
                    "The booking conflicted with a concurrent change. Please retry.",
                    pg),

            _ => null
        };

        return translated is not null;
    }

    private static BookingConflictException BookingConflict(Exception exception, PostgresException pg)
    {
        var booking = (exception as DbUpdateException)?.Entries
            .Select(e => e.Entity)
            .OfType<Booking>()
            .FirstOrDefault();

        return booking is null
            ? new BookingConflictException(
                BookingConflictReason.Overlap, "The room is already booked for part of this period.", pg)
            : new BookingConflictException(booking.RoomId, booking.Start, booking.End, pg);
    }

    private static PostgresException? FindPostgresException(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is PostgresException pg)
                return pg;
        }

        return null;
    }
}
