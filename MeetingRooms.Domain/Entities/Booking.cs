using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Entities;

public sealed class Booking
{
    public int Id { get; private set; }
    public int RoomId { get; private set; }
    public int UserId { get; private set; }
    public string Title { get; private set; } = null!;
    public DateTimeOffset Start { get; private set; }
    public DateTimeOffset End { get; private set; }
    public BookingStatus Status { get; private set; }
    public decimal? PriceEur { get; private set; }
    public DateTimeOffset? PaymentExpiresAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    private Booking() { }

    private Booking(
        int roomId, int userId, string title, DateTimeOffset start, DateTimeOffset end,
        BookingStatus status, decimal? priceEur, DateTimeOffset? paymentExpiresAt)
    {
        RoomId = roomId;
        UserId = userId;
        Title = title;
        Start = start;
        End = end;
        Status = status;
        PriceEur = priceEur;
        PaymentExpiresAt = paymentExpiresAt;
    }

    // A free room is confirmed at once; a paid room waits for payment until paymentExpiresAt.
    public static Booking Create(
        Room room, int userId, string title, DateTimeOffset start, DateTimeOffset end, DateTimeOffset paymentExpiresAt)
    {
        if (userId <= 0)
            throw new DomainValidationException("User id must be a positive number.");

        if (string.IsNullOrWhiteSpace(title))
            throw new DomainValidationException("Booking title is required.");

        if (end <= start)
            throw new DomainValidationException("Booking end must be strictly after its start.");

        title = title.Trim();
        start = start.ToUniversalTime();
        end = end.ToUniversalTime();

        if (room.PricePerHourEur is not { } pricePerHour)
            return new Booking(room.Id, userId, title, start, end, BookingStatus.Confirmed, null, null);

        return new Booking(
            room.Id, userId, title, start, end,
            BookingStatus.PendingPayment,
            CalculatePrice(pricePerHour, end - start),
            paymentExpiresAt.ToUniversalTime());
    }

    // A late payment must not confirm the booking: its slot may already be taken by someone else.
    public void ConfirmPayment(DateTimeOffset nowUtc)
    {
        if (Status == BookingStatus.PendingPayment && nowUtc >= PaymentExpiresAt)
            throw new PaymentWindowExpiredException(Id, PaymentExpiresAt!.Value);

        MoveTo(BookingStatus.Confirmed, BookingStatus.PendingPayment);
    }

    public void FailPayment() =>
        MoveTo(BookingStatus.PaymentFailed, BookingStatus.PendingPayment);

    public void Expire(DateTimeOffset nowUtc)
    {
        if (Status != BookingStatus.PendingPayment || nowUtc < PaymentExpiresAt)
            throw new InvalidBookingStateException(Id, Status, BookingStatus.Expired);

        Status = BookingStatus.Expired;
    }

    public void Cancel(DateTimeOffset nowUtc)
    {
        MoveTo(BookingStatus.Cancelled, BookingStatus.Confirmed, BookingStatus.PendingPayment);
        CancelledAt = nowUtc.ToUniversalTime();
    }

    private void MoveTo(BookingStatus to, params BookingStatus[] allowedFrom)
    {
        if (!allowedFrom.Contains(Status))
            throw new InvalidBookingStateException(Id, Status, to);

        Status = to;
    }

    // Partial hours are charged pro rata and rounded to cents.
    private static decimal CalculatePrice(decimal pricePerHour, TimeSpan duration) =>
        Math.Round(pricePerHour * duration.Ticks / TimeSpan.TicksPerHour, 2, MidpointRounding.AwayFromZero);
}
