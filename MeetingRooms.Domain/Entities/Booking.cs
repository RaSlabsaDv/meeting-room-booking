using MeetingRooms.Domain.Currencies;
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
    public decimal? OriginalAmount { get; private set; }
    public string? OriginalCurrency { get; private set; }
    public decimal? AmountEur { get; private set; }
    public decimal? ExchangeRate { get; private set; }
    public DateOnly? ExchangeRateDate { get; private set; }
    public string? ExchangeRateSource { get; private set; }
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

    // A free room is confirmed at once and ignores the offered amount.
    // A paid room needs an offered amount that covers the price and then waits for payment until paymentExpiresAt.
    public static Booking Create(
        Room room, int userId, string title, DateTimeOffset start, DateTimeOffset end,
        DateTimeOffset paymentExpiresAt, CurrencyConversion? offeredAmount = null)
    {
        if (userId <= 0)
            throw new DomainValidationException("User id must be a positive number.");

        if (string.IsNullOrWhiteSpace(title))
            throw new DomainValidationException("Booking title is required.");

        EnsureValidPeriod(start, end);

        title = title.Trim();
        start = start.ToUniversalTime();
        end = end.ToUniversalTime();

        if (room.PricePerHourEur is not { } pricePerHour)
            return new Booking(room.Id, userId, title, start, end, BookingStatus.Confirmed, null, null);

        if (offeredAmount is null)
            throw new DomainValidationException("Amount and currency are required to book a paid room.");

        var price = CalculatePrice(pricePerHour, end - start);
        if (offeredAmount.AmountEur < price)
            throw new DomainValidationException(
                $"The amount {offeredAmount.OriginalAmount} {offeredAmount.OriginalCurrency} " +
                $"({offeredAmount.AmountEur} EUR) does not cover the price of {price} EUR.");

        return new Booking(
            room.Id, userId, title, start, end,
            BookingStatus.PendingPayment,
            price,
            paymentExpiresAt.ToUniversalTime())
        {
            OriginalAmount = offeredAmount.OriginalAmount,
            OriginalCurrency = offeredAmount.OriginalCurrency,
            AmountEur = offeredAmount.AmountEur,
            ExchangeRate = offeredAmount.Rate,
            ExchangeRateDate = offeredAmount.RateDate,
            ExchangeRateSource = offeredAmount.RateSource
        };
    }

    public static void EnsureValidPeriod(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start)
            throw new DomainValidationException("Booking end must be strictly after its start.");
    }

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

    // The slot went to another booking before this one's payment arrived, so it can no longer be confirmed.
    public void ExpireBecauseSlotTaken() =>
        MoveTo(BookingStatus.Expired, BookingStatus.PendingPayment);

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

    // The price of a booking of the given length in a paid room. Partial hours are charged pro rata and the result
    // is rounded to cents, midpoints away from zero. Public so that quotes (such as availability search) always
    // match what a booking is actually charged.
    public static decimal CalculatePrice(decimal pricePerHourEur, TimeSpan duration) =>
        Math.Round(pricePerHourEur * duration.Ticks / TimeSpan.TicksPerHour, 2, MidpointRounding.AwayFromZero);
}
