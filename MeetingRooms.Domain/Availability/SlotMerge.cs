namespace MeetingRooms.Domain.Availability;

// One room's slots with the keys they are ranked by. Cost and surplus are the same for every slot of a room, and
// Slots must be ordered by start; it may be lazy and is read only as far as the caller reads the merge.
public sealed record RankedRoom(int RoomId, decimal Cost, int Surplus, IEnumerable<TimeInterval> Slots);

// Merges the slots of many rooms into one ordered stream without sorting them all. Because cost and surplus are
// per room and each room's slots are already ordered by start:
// - Time merges all rooms at once, by (start, cost, surplus, room id);
// - Cost walks groups of rooms with the same cost, cheapest first, and merges each group by
//   (start, surplus, room id);
// - CapacityFit walks groups of rooms with the same surplus, smallest first, and merges each group by
//   (start, cost, room id).
// Taking the first n items reads at most n slots plus one per room of the groups it reached.
public static class SlotMerge
{
    public static IEnumerable<(RankedRoom Room, TimeInterval Slot)> Merge(IEnumerable<RankedRoom> rooms, AvailabilitySort sort)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        var list = rooms.ToList();
        var comparer = Comparer<(RankedRoom Room, TimeInterval Slot)>.Create((a, b) => Compare(sort, a, b));

        IEnumerable<List<RankedRoom>> groups = sort switch
        {
            AvailabilitySort.Time => [list],
            AvailabilitySort.Cost => list.GroupBy(r => r.Cost).OrderBy(g => g.Key).Select(g => g.ToList()),
            AvailabilitySort.CapacityFit => list.GroupBy(r => r.Surplus).OrderBy(g => g.Key).Select(g => g.ToList()),
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort.")
        };

        return groups.SelectMany(group => MergeGroup(group, comparer));
    }

    // The full order of the given sort, used inside a group (where the group key is equal) and by tests.
    public static int Compare(AvailabilitySort sort, (RankedRoom Room, TimeInterval Slot) a, (RankedRoom Room, TimeInterval Slot) b)
    {
        var result = sort switch
        {
            AvailabilitySort.Time => Chain(
                a.Slot.Start.CompareTo(b.Slot.Start), a.Room.Cost.CompareTo(b.Room.Cost), a.Room.Surplus.CompareTo(b.Room.Surplus)),
            AvailabilitySort.Cost => Chain(
                a.Room.Cost.CompareTo(b.Room.Cost), a.Slot.Start.CompareTo(b.Slot.Start), a.Room.Surplus.CompareTo(b.Room.Surplus)),
            AvailabilitySort.CapacityFit => Chain(
                a.Room.Surplus.CompareTo(b.Room.Surplus), a.Slot.Start.CompareTo(b.Slot.Start), a.Room.Cost.CompareTo(b.Room.Cost)),
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort.")
        };

        return result != 0 ? result : a.Room.RoomId.CompareTo(b.Room.RoomId);
    }

    private static int Chain(int first, int second, int third) =>
        first != 0 ? first : second != 0 ? second : third;

    // A k-way merge: the queue holds the next slot of each room, and the smallest one is taken each time.
    private static IEnumerable<(RankedRoom Room, TimeInterval Slot)> MergeGroup(
        List<RankedRoom> rooms, IComparer<(RankedRoom Room, TimeInterval Slot)> comparer)
    {
        var queue = new PriorityQueue<IEnumerator<TimeInterval>, (RankedRoom Room, TimeInterval Slot)>(comparer);
        var streams = new List<IEnumerator<TimeInterval>>(rooms.Count);

        try
        {
            foreach (var room in rooms)
            {
                var stream = room.Slots.GetEnumerator();
                streams.Add(stream);

                if (stream.MoveNext())
                    queue.Enqueue(stream, (room, stream.Current));
            }

            while (queue.TryDequeue(out var stream, out var next))
            {
                yield return next;

                if (stream.MoveNext())
                    queue.Enqueue(stream, (next.Room, stream.Current));
            }
        }
        finally
        {
            foreach (var stream in streams)
                stream.Dispose();
        }
    }
}
