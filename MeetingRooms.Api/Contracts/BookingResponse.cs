using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Api.Contracts;

public sealed record BookingResponse(
    int Id,
    int RoomId,
    int UserId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Status,
    decimal? PriceEur,
    DateTimeOffset? PaymentExpiresAt,
    DateTimeOffset? CancelledAt)
{
    public static BookingResponse FromEntity(Booking booking) => new(
        booking.Id,
        booking.RoomId,
        booking.UserId,
        booking.Title,
        booking.Start,
        booking.End,
        booking.Status.ToString(),
        booking.PriceEur,
        booking.PaymentExpiresAt,
        booking.CancelledAt);
}
