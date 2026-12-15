namespace MeetingRooms.Domain.Options;

public sealed class BookingOptions
{
    public const string SectionName = "Booking";

    // How long a booking of a paid room holds its slot while waiting for payment.
    public TimeSpan PaymentWindow { get; init; } = TimeSpan.FromMinutes(15);

    // The background job that stores Expired on overdue PendingPayment bookings. Slot availability does not depend
    // on it: creation expires overdue bookings under the room lock. The job keeps stored statuses current for
    // reads such as reports, and cancels the open payments of those bookings.
    public bool ExpirationJobEnabled { get; init; } = true;

    // PeriodicTimer accepts 1 ms up to about 49.7 days.
    public static readonly TimeSpan MinExpirationJobInterval = TimeSpan.FromMilliseconds(1);
    public static readonly TimeSpan MaxExpirationJobInterval = TimeSpan.FromDays(49);

    public TimeSpan ExpirationJobInterval { get; init; } = TimeSpan.FromMinutes(1);
}
