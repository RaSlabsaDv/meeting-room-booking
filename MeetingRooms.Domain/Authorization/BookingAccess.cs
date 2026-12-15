using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Authorization;

// Resource-based checks for a booking and everything that belongs to it (its payments included).
public static class BookingAccess
{
    public static void EnsureOwnerOrAdmin(this ICurrentUser currentUser, Booking booking)
    {
        if (booking.UserId != currentUser.UserId && !currentUser.IsAdmin)
            throw new ForbiddenException($"Booking {booking.Id} is available only to its owner or an admin.");
    }

    public static void EnsureOwner(this ICurrentUser currentUser, Booking booking)
    {
        if (booking.UserId != currentUser.UserId)
            throw new ForbiddenException($"Only the owner of booking {booking.Id} can do this.");
    }
}
