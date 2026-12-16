using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Services;

// Finds rooms and times where a meeting fits. Two queries per search, however many rooms and slots: the active
// rooms with enough seats, then the blocking bookings of all rooms that can appear, at once. Everything else
// happens in memory, without listing every slot: totals are counted per free gap, and only the slots returned are
// produced, by merging the rooms' ordered slot streams.
//
// When nothing matches, up to three alternatives per reason are offered: later times (same constraints, the 7 days
// after the range), rooms slightly over budget, and rooms in other locations. They come from the same two queries.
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

    // Alternatives: how far after the range later times are looked for, how much over budget is still offered,
    // and how many are returned.
    public static readonly TimeSpan LaterTimeWindow = TimeSpan.FromDays(7);
    public const decimal OverBudgetTolerance = 1.2m;
    public const int MaxAlternativesPerReason = 3;
    // A safeguard: with three reasons of at most three each, at most 9 can be offered today. It keeps the response
    // bounded if a reason is added or the per-reason cap is raised.
    public const int MaxAlternatives = 10;

    public async Task<AvailabilityResult> SearchAsync(AvailabilitySearch search, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        Validate(search, now);

        var from = search.From.ToUniversalTime();
        var to = search.To.ToUniversalTime();
        var location = string.IsNullOrWhiteSpace(search.Location) ? null : search.Location.Trim();
        var laterEnd = Min(to + LaterTimeWindow, LatestTo(now));

        var matching = new List<PricedRoom>();
        var overBudget = new List<PricedRoom>();
        var elsewhere = new List<PricedRoom>();
        IReadOnlyList<RoomBusyInterval> busy = [];

        // One snapshot for both queries, so a room and its bookings are read at the same moment.
        await unitOfWork.ExecuteReadOnlyAsync(async txCt =>
        {
            matching.Clear();
            overBudget.Clear();
            elsewhere.Clear();

            // Location and budget are checked here, not in SQL: rooms that miss them can still be alternatives,
            // and the cost must be the exact amount a booking is charged.
            foreach (var room in await rooms.GetSearchCandidatesAsync(search.Participants, txCt))
            {
                var priced = new PricedRoom(room, CostOf(room, search.Duration), room.Capacity - search.Participants);
                var inLocation = location is null
                                 || string.Equals(room.Location?.Trim(), location, StringComparison.OrdinalIgnoreCase);
                var withinBudget = search.MaxBudgetEur is not { } budget || priced.Cost <= budget;

                if (inLocation && withinBudget)
                    matching.Add(priced);
                else if (inLocation && priced.Cost <= search.MaxBudgetEur * OverBudgetTolerance)
                    overBudget.Add(priced);
                else if (!inLocation && withinBudget)
                    elsewhere.Add(priced);
            }

            // Later times are looked for only in matching rooms, so only they need bookings past `to`. Over-budget
            // and other-location rooms are offered only inside the range, so they are read up to `to`, and not at
            // all when the range has already passed: then they cannot offer anything.
            var matchingWindow = new BlockingWindow(
                matching.Select(r => r.Room.Id).ToList(), from, matching.Count > 0 ? laterEnd : to);
            var othersWindow = new BlockingWindow(
                now < to ? overBudget.Concat(elsewhere).Select(r => r.Room.Id).ToList() : [], from, to);

            busy = matchingWindow.RoomIds.Count == 0 && othersWindow.RoomIds.Count == 0
                ? []
                : await bookings.GetBlockingIntervalsAsync(matchingWindow, othersWindow, now, txCt);
        }, ct);

        var busyByRoom = busy.ToLookup(b => b.RoomId, b => new TimeInterval(b.Start, b.End));

        var matchingGaps = Gaps(matching, from, to, now, busyByRoom);
        var totalCount = matchingGaps.Sum(r => FreeSlotFinder.CountSlots(r.Gaps, search.Duration));
        var suggestions = Ranked(matchingGaps, search, search.Limit);

        IReadOnlyList<AlternativeSuggestion> alternatives = totalCount == 0
            ? Alternatives(search, matching, overBudget, elsewhere, from, to, laterEnd, now, busyByRoom)
            : [];

        return new AvailabilityResult(suggestions, totalCount, alternatives);
    }

    private static List<AlternativeSuggestion> Alternatives(
        AvailabilitySearch search,
        List<PricedRoom> matching,
        List<PricedRoom> overBudget,
        List<PricedRoom> elsewhere,
        DateTimeOffset from,
        DateTimeOffset to,
        DateTimeOffset laterEnd,
        DateTimeOffset now,
        ILookup<int, TimeInterval> busyByRoom)
    {
        var alternatives = new List<AlternativeSuggestion>();

        if (laterEnd > to)
            Add(AlternativeReason.LaterTime, Gaps(matching, to, laterEnd, now, busyByRoom));

        Add(AlternativeReason.OverBudget, Gaps(overBudget, from, to, now, busyByRoom));
        Add(AlternativeReason.OtherLocation, Gaps(elsewhere, from, to, now, busyByRoom));

        return alternatives.Take(MaxAlternatives).ToList();

        void Add(AlternativeReason reason, List<(PricedRoom Room, IReadOnlyList<TimeInterval> Gaps)> rooms) =>
            alternatives.AddRange(Ranked(rooms, search, MaxAlternativesPerReason)
                .Select(slot => new AlternativeSuggestion(slot, reason)));
    }

    private static List<(PricedRoom Room, IReadOnlyList<TimeInterval> Gaps)> Gaps(
        List<PricedRoom> rooms, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, ILookup<int, TimeInterval> busyByRoom) =>
        rooms.Select(r => (r, FreeSlotFinder.FindGaps(from, to, now, busyByRoom[r.Room.Id]))).ToList();

    // The first `count` slots of the rooms in the requested order, produced lazily from each room's gaps.
    private static List<SlotSuggestion> Ranked(
        List<(PricedRoom Room, IReadOnlyList<TimeInterval> Gaps)> rooms, AvailabilitySearch search, int count)
    {
        var byId = rooms.ToDictionary(r => r.Room.Room.Id, r => r.Room);

        return SlotMerge
            .Merge(
                rooms.Select(r => new RankedRoom(
                    r.Room.Room.Id, r.Room.Cost, r.Room.Surplus, FreeSlotFinder.EnumerateSlots(r.Gaps, search.Duration))),
                search.Sort)
            .Take(count)
            .Select(ranked =>
            {
                var room = byId[ranked.Room.RoomId];
                return new SlotSuggestion(
                    room.Room.Id, room.Room.Name, room.Room.Capacity, room.Room.Location,
                    ranked.Slot.Start, ranked.Slot.End, ranked.Slot.Duration, room.Cost, room.Room.IsPaid);
            })
            .ToList();
    }

    // The same calculation a booking of this length is charged with; it does not depend on the time of day.
    private static decimal CostOf(RoomCandidate room, TimeSpan duration) =>
        room.PricePerHourEur is { } pricePerHour ? Booking.CalculatePrice(pricePerHour, duration) : 0m;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;

    private sealed record PricedRoom(RoomCandidate Room, decimal Cost, int Surplus);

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

        if (search.Limit is < 1 or > AvailabilitySearch.MaxLimit)
            throw new DomainValidationException($"The limit must be from 1 to {AvailabilitySearch.MaxLimit}.");

        if (!Enum.IsDefined(search.Sort))
            throw new DomainValidationException($"Unknown sort '{search.Sort}'.");
    }
}
