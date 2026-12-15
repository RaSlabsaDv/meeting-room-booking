namespace MeetingRooms.Domain.Abstractions;

// What one expiration run changed: bookings moved to Expired and their open payments moved to Cancelled.
public sealed record ExpirationResult(int ExpiredBookings, int CancelledPayments);
