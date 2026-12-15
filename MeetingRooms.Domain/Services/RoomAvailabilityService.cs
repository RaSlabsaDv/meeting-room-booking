using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Services;

// Finds rooms and times where a meeting fits. Two queries per search, however many rooms and slots: the candidate
// rooms, then the blocking bookings of all those rooms at once. Everything else happens in memory.
//
// Reads take no locks, so the result is a snapshot: booking a suggested slot still goes through the locked create
// path, which answers 409 if the slot was taken meanwhile. A booking blocks a slot by the same rule and the same
// clock as there: Confirmed, or PendingPayment whose payment window is still open.
public sealed class RoomAvailabilityService(
    IRoomRepository rooms,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IRoomAvailabilityService
{
    public static readonly TimeSpan MaxSearchRange = TimeSpan.FromDays(30);

    // Searches start no earlier than this and end at most MaxYearsAhead after now. Besides keeping searches
    // meaningful, the bounds keep every computed time far from DateTimeOffset's limits.
    public static readonly DateTimeOffset EarliestFrom = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public const int MaxYearsAhead = 1;

    public static DateTimeOffset LatestTo(DateTimeOffset nowUtc) => nowUtc.AddYears(MaxYearsAhead);

    // A safety cap on the response size until results are paged.
    public const int MaxResults = 200;

    public async Task<AvailabilityResult> SearchAsync(AvailabilitySearch search, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        Validate(search, now);

        var from = search.From.ToUniversalTime();
        var to = search.To.ToUniversalTime();
        var location = string.IsNullOrWhiteSpace(search.Location) ? null : search.Location.Trim();

        var priced = new List<(RoomCandidate Room, decimal Cost)>();
        IReadOnlyList<RoomBusyInterval> busy = [];

        // One snapshot for both queries, so a room and its bookings are read at the same moment.
        await unitOfWork.ExecuteReadOnlyAsync(async txCt =>
        {
            priced.Clear();

            foreach (var room in await rooms.GetSearchCandidatesAsync(search.Participants, txCt))
            {
                if (location is not null && !string.Equals(room.Location?.Trim(), location, StringComparison.OrdinalIgnoreCase))
                    continue;

                // The same calculation a booking of this length is charged with; it does not depend on the time of day.
                var cost = room.PricePerHourEur is { } pricePerHour ? Booking.CalculatePrice(pricePerHour, search.Duration) : 0m;
                if (cost > search.MaxBudgetEur)
                    continue;

                priced.Add((room, cost));
            }

            busy = priced.Count == 0
                ? []
                : await bookings.GetBlockingIntervalsAsync(priced.Select(r => r.Room.Id).ToList(), from, to, now, txCt);
        }, ct);

        var busyByRoom = busy.ToLookup(b => b.RoomId, b => new TimeInterval(b.Start, b.End));

        var suggestions = priced
            .SelectMany(r => FreeSlotFinder
                .FindSlots(from, to, now, search.Duration, busyByRoom[r.Room.Id])
                .Select(slot => new SlotSuggestion(
                    r.Room.Id, r.Room.Name, r.Room.Capacity, r.Room.Location,
                    slot.Start, slot.End, slot.Duration, r.Cost, r.Room.IsPaid)))
            .OrderBy(s => s.Start)
            .ThenBy(s => s.RoomId)
            .ToList();

        return new AvailabilityResult(suggestions.Take(MaxResults).ToList(), suggestions.Count);
    }

    // The API validates the same rules first; these keep the service safe on its own.
    private static void Validate(AvailabilitySearch search, DateTimeOffset now)
    {
        if (search.From < EarliestFrom)
            throw new DomainValidationException($"The search must not start before {EarliestFrom:yyyy-MM-dd}.");

        if (search.To > LatestTo(now))
            throw new DomainValidationException($"The search must end within {MaxYearsAhead} year from now.");

        if (search.To <= search.From)
            throw new DomainValidationException("The search range must end after it starts.");

        if (search.To - search.From > MaxSearchRange)
            throw new DomainValidationException($"The search range must not exceed {MaxSearchRange.TotalDays} days.");

        if (search.Duration < FreeSlotFinder.Step
            || search.Duration > FreeSlotFinder.MaxDuration
            || search.Duration.Ticks % FreeSlotFinder.Step.Ticks != 0)
            throw new DomainValidationException(
                $"The duration must be a multiple of {FreeSlotFinder.Step.TotalMinutes} minutes, " +
                $"from {FreeSlotFinder.Step.TotalMinutes} minutes to {FreeSlotFinder.MaxDuration.TotalHours} hours.");

        if (search.Duration > search.To - search.From)
            throw new DomainValidationException("The duration must not be longer than the search range.");

        if (search.Participants < 1)
            throw new DomainValidationException("At least one participant is required.");

        if (search.MaxBudgetEur < 0)
            throw new DomainValidationException("The budget must not be negative.");
    }
}
