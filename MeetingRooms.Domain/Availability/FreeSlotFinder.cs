namespace MeetingRooms.Domain.Availability;

// Finds the start times at which a meeting fits into one room's schedule. Pure: no I/O, no clock of its own.
//
// All times are compared and returned in UTC. Intervals are half-open [start, end), so a slot may end exactly where
// a booking starts or where the search window ends. Start times lie on the UTC quarter-hour grid (:00, :15, :30, :45);
// every real-world UTC offset is a multiple of 15 minutes, so these are local quarter hours too.
public static class FreeSlotFinder
{
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(24);

    // Every slot of the given duration in [max(from, now), to) that no blocking interval overlaps, ordered by start.
    // Blocking intervals may come in any order and may overlap or touch each other or the window's edges.
    public static IReadOnlyList<TimeInterval> FindSlots(
        DateTimeOffset from,
        DateTimeOffset to,
        DateTimeOffset now,
        TimeSpan duration,
        IEnumerable<TimeInterval> blocking)
    {
        ArgumentNullException.ThrowIfNull(blocking);

        if (duration <= TimeSpan.Zero || duration > MaxDuration || duration.Ticks % Step.Ticks != 0)
            throw new ArgumentException(
                $"Duration must be a multiple of {Step.TotalMinutes} minutes, from {Step} to {MaxDuration}.", nameof(duration));

        if (to <= from)
            throw new ArgumentException("The search window must end after it starts.", nameof(to));

        var windowStart = Max(from, now).ToUniversalTime();
        var windowEnd = to.ToUniversalTime();

        var slots = new List<TimeInterval>();
        if (windowStart >= windowEnd)
            return slots;

        foreach (var gap in FreeGaps(windowStart, windowEnd, Merge(Clip(blocking, windowStart, windowEnd))))
        {
            for (var start = CeilToQuarter(gap.Start); start + duration <= gap.End; start += Step)
                slots.Add(new TimeInterval(start, start + duration));
        }

        return slots;
    }

    // The value itself if it is already on a UTC quarter hour, otherwise the next quarter hour, in UTC.
    // Seconds and smaller units count: 09:00:00.0000001 becomes 09:15.
    public static DateTimeOffset CeilToQuarter(DateTimeOffset value)
    {
        var ticks = value.UtcTicks;
        var remainder = ticks % Step.Ticks;

        return new DateTimeOffset(remainder == 0 ? ticks : ticks - remainder + Step.Ticks, TimeSpan.Zero);
    }

    // The parts of the intervals that fall inside [windowStart, windowEnd), in UTC, ordered by start.
    private static List<TimeInterval> Clip(IEnumerable<TimeInterval> intervals, DateTimeOffset windowStart, DateTimeOffset windowEnd)
    {
        var clipped = new List<TimeInterval>();

        foreach (var interval in intervals)
        {
            if (interval.End <= interval.Start)
                throw new ArgumentException(
                    $"A blocking interval must end after it starts: {interval.Start:O} – {interval.End:O}.", nameof(intervals));

            var start = Max(interval.Start, windowStart).ToUniversalTime();
            var end = Min(interval.End, windowEnd).ToUniversalTime();

            if (start < end)
                clipped.Add(new TimeInterval(start, end));
        }

        clipped.Sort((a, b) => a.Start.CompareTo(b.Start));
        return clipped;
    }

    // Joins sorted intervals that overlap or touch, so each gap between the results is really free.
    private static List<TimeInterval> Merge(List<TimeInterval> sorted)
    {
        var merged = new List<TimeInterval>();

        foreach (var interval in sorted)
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End)
                merged[^1] = merged[^1] with { End = Max(merged[^1].End, interval.End) };
            else
                merged.Add(interval);
        }

        return merged;
    }

    // The free parts of [windowStart, windowEnd) between sorted, disjoint intervals that lie inside it.
    private static IEnumerable<TimeInterval> FreeGaps(DateTimeOffset windowStart, DateTimeOffset windowEnd, List<TimeInterval> busy)
    {
        var cursor = windowStart;

        foreach (var interval in busy)
        {
            if (interval.Start > cursor)
                yield return new TimeInterval(cursor, interval.Start);

            cursor = interval.End;
        }

        if (cursor < windowEnd)
            yield return new TimeInterval(cursor, windowEnd);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;
}
