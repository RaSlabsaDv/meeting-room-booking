using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

public interface IBookingService
{
    Task<Booking> GetByIdAsync(int bookingId, CancellationToken ct = default);

    Task<Booking> CreateAsync(
        int roomId, string title, DateTimeOffset start, DateTimeOffset end,
        decimal? amount = null, string? currency = null, CancellationToken ct = default);

    Task<Booking> CancelAsync(int bookingId, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetScheduleAsync(int roomId, DateOnly date, CancellationToken ct = default);
}
