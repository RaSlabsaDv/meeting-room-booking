namespace MeetingRooms.Domain.Options;

public sealed class BookingOptions
{
    public const string SectionName = "Booking";

    // How long a booking of a paid room holds its slot while waiting for payment.
    public TimeSpan PaymentWindow { get; init; } = TimeSpan.FromMinutes(15);
}
