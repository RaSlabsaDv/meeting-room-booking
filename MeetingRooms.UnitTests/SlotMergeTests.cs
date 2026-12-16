using System.Globalization;
using FluentAssertions;
using MeetingRooms.Domain.Availability;

namespace MeetingRooms.UnitTests;

public sealed class SlotMergeTests
{
    private static readonly DateOnly Day = new(2031, 3, 10);
    private static readonly TimeSpan HalfHour = TimeSpan.FromMinutes(30);

    // Five rooms (id, cost, surplus, starts). A and E tie on everything but the id; D shares A's cost but has a
    // smaller surplus and starts later; B shares D's surplus but costs more.
    private static readonly RankedRoom A = Room(1, 0m, 6, "09:00", "09:15", "09:30");
    private static readonly RankedRoom B = Room(2, 10m, 1, "09:00", "09:15", "09:30");
    private static readonly RankedRoom C = Room(3, 5m, 2, "09:30");
    private static readonly RankedRoom D = Room(4, 0m, 1, "09:30");
    private static readonly RankedRoom E = Room(5, 0m, 6, "09:00", "09:15", "09:30");

    [Fact]
    public void Time_OrdersByStart_ThenCost_ThenSurplus_ThenRoom()
    {
        Labels(SlotMerge.Merge([A, B, C, D, E], AvailabilitySort.Time)).Should().Equal(
            "A 09:00", "E 09:00", "B 09:00",
            "A 09:15", "E 09:15", "B 09:15",
            "D 09:30", "A 09:30", "E 09:30", "C 09:30", "B 09:30");
    }

    [Fact]
    public void Cost_OrdersByCost_ThenStart_ThenSurplus_ThenRoom()
    {
        // D has the smallest surplus of the free rooms, but starts later, and start comes before surplus.
        Labels(SlotMerge.Merge([A, B, C, D, E], AvailabilitySort.Cost)).Should().Equal(
            "A 09:00", "E 09:00", "A 09:15", "E 09:15", "D 09:30", "A 09:30", "E 09:30",
            "C 09:30",
            "B 09:00", "B 09:15", "B 09:30");
    }

    [Fact]
    public void CapacityFit_OrdersBySurplus_ThenStart_ThenCost_ThenRoom()
    {
        // B and D share the smallest surplus; at 09:30 the cheaper D comes first.
        Labels(SlotMerge.Merge([A, B, C, D, E], AvailabilitySort.CapacityFit)).Should().Equal(
            "B 09:00", "B 09:15", "D 09:30", "B 09:30",
            "C 09:30",
            "A 09:00", "E 09:00", "A 09:15", "E 09:15", "A 09:30", "E 09:30");
    }

    [Theory]
    [InlineData(AvailabilitySort.Time)]
    [InlineData(AvailabilitySort.Cost)]
    [InlineData(AvailabilitySort.CapacityFit)]
    public void Merge_EqualsAFullSort_OnRandomRooms(AvailabilitySort sort)
    {
        var random = new Random(42);
        var rooms = Enumerable.Range(1, 40)
            .Select(id => Room(
                id,
                random.Next(4) * 12.5m,
                random.Next(5),
                Enumerable.Range(0, 96).Where(_ => random.Next(3) == 0).Select(q => At("00:00").AddMinutes(15 * q)).ToArray()))
            .ToList();

        var all = rooms.SelectMany(r => r.Slots.Select(s => (Room: r, Slot: s))).ToList();
        var expected = sort switch
        {
            AvailabilitySort.Time => all.OrderBy(x => x.Slot.Start).ThenBy(x => x.Room.Cost).ThenBy(x => x.Room.Surplus),
            AvailabilitySort.Cost => all.OrderBy(x => x.Room.Cost).ThenBy(x => x.Slot.Start).ThenBy(x => x.Room.Surplus),
            _ => all.OrderBy(x => x.Room.Surplus).ThenBy(x => x.Slot.Start).ThenBy(x => x.Room.Cost)
        };

        SlotMerge.Merge(rooms, sort).Select(Key).Should().Equal(expected.ThenBy(x => x.Room.RoomId).Select(Key));
    }

    [Theory]
    [InlineData(AvailabilitySort.Time)]
    [InlineData(AvailabilitySort.Cost)]
    [InlineData(AvailabilitySort.CapacityFit)]
    public void Merge_ReadsOnlyAsFarAsTheCallerTakes(AvailabilitySort sort)
    {
        // Endless slot streams: the merge would never finish if it read them all.
        var streams = Enumerable.Range(1, 5).Select(_ => new EndlessSlots()).ToList();
        var rooms = streams.Select((s, i) => new RankedRoom(i + 1, i * 1m, i, s)).ToList();

        var taken = SlotMerge.Merge(rooms, sort).Take(10).ToList();

        taken.Should().HaveCount(10);
        streams.Sum(s => s.Read).Should().BeLessThanOrEqualTo(10 + rooms.Count);
    }

    [Fact]
    public void Cost_NeverReadsTheRoomsOfALaterGroup_WhileTheFirstGroupSuffices()
    {
        var cheap = new EndlessSlots();
        var expensive = new EndlessSlots();

        SlotMerge.Merge([new RankedRoom(1, 5m, 0, expensive), new RankedRoom(2, 0m, 0, cheap)], AvailabilitySort.Cost)
            .Take(20).Should().OnlyContain(x => x.Room.RoomId == 2);

        expensive.Read.Should().Be(0);
    }

    [Theory]
    [InlineData(AvailabilitySort.Time)]
    [InlineData(AvailabilitySort.Cost)]
    [InlineData(AvailabilitySort.CapacityFit)]
    public void ARoomWithoutSlots_AmongOthers_IsSkipped(AvailabilitySort sort)
    {
        // The empty room ranks first by every key, so a merge that queued it would be noticed.
        var empty = Room(4, 0m, 0);

        var merged = SlotMerge.Merge([A, empty, C], sort).ToList();

        merged.Should().NotContain(x => x.Room.RoomId == empty.RoomId);
        Labels(merged).Should().Equal(Labels(SlotMerge.Merge([A, C], sort)));
        Labels(merged).Should().HaveCount(4);
    }

    [Theory]
    [InlineData(AvailabilitySort.Time)]
    [InlineData(AvailabilitySort.Cost)]
    [InlineData(AvailabilitySort.CapacityFit)]
    public void ASingleRoom_YieldsItsSlotsInOrder(AvailabilitySort sort)
    {
        Labels(SlotMerge.Merge([B], sort)).Should().Equal("B 09:00", "B 09:15", "B 09:30");
    }

    [Fact]
    public void Merge_OfNoRooms_IsEmpty()
    {
        SlotMerge.Merge([], AvailabilitySort.Time).Should().BeEmpty();
    }

    private static RankedRoom Room(int id, decimal cost, int surplus, params string[] starts) =>
        Room(id, cost, surplus, starts.Select(At).ToArray());

    private static RankedRoom Room(int id, decimal cost, int surplus, DateTimeOffset[] starts) =>
        new(id, cost, surplus, starts.Select(s => new TimeInterval(s, s + HalfHour)).ToList());

    private static (int RoomId, DateTimeOffset Start) Key((RankedRoom Room, TimeInterval Slot) x) => (x.Room.RoomId, x.Slot.Start);

    private static IEnumerable<string> Labels(IEnumerable<(RankedRoom Room, TimeInterval Slot)> merged) =>
        merged.Select(x => $"{"?ABCDE"[x.Room.RoomId]} {x.Slot.Start.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)}");

    private static DateTimeOffset At(string time) =>
        new(Day.ToDateTime(TimeOnly.Parse(time, CultureInfo.InvariantCulture)), TimeSpan.Zero);

    // Quarter-hour slots without end, counting how many were read.
    private sealed class EndlessSlots : IEnumerable<TimeInterval>
    {
        public int Read { get; private set; }

        public IEnumerator<TimeInterval> GetEnumerator()
        {
            for (var start = At("00:00"); ; start = start.AddMinutes(15))
            {
                Read++;
                yield return new TimeInterval(start, start + HalfHour);
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
