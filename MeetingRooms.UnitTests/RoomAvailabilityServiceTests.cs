using FluentAssertions;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Services;

namespace MeetingRooms.UnitTests;

// Which bookings a search reads: matching rooms up to the later-time horizon, the other rooms only up to `to`.
public sealed class RoomAvailabilityServiceTests
{
    private static readonly DateTimeOffset Now = new(2031, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset From = new(2031, 3, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2031, 3, 10, 12, 0, 0, TimeSpan.Zero);

    // For 4 participants, a 60-minute meeting in HQ with a budget of 20.00.
    private static readonly RoomCandidate Matching = new(1, "Matching", 10, "HQ", null);
    private static readonly RoomCandidate OverBudget = new(2, "Over budget", 10, "HQ", 22m);
    private static readonly RoomCandidate Elsewhere = new(3, "Elsewhere", 10, "Annex", null);

    [Fact]
    public async Task SearchWithResults_ReadsMatchingRoomsSevenDaysPastTo_AndTheOthersOnlyUpToTo()
    {
        var (result, call) = await SearchAsync([Matching, OverBudget, Elsewhere], From, To);

        result.TotalCount.Should().BeGreaterThan(0);
        ShouldRead(call.Matching, new[] { 1 }, From, To.AddDays(7));
        ShouldRead(call.Others, new[] { 2, 3 }, From, To);
    }

    [Fact]
    public async Task SearchWhereNoRoomMatches_ReadsNothingPastTo()
    {
        var (result, call) = await SearchAsync([OverBudget, Elsewhere], From, To);

        result.TotalCount.Should().Be(0);
        result.Alternatives.Should().NotBeEmpty();
        ShouldRead(call.Matching, Array.Empty<int>(), From, To);
        ShouldRead(call.Others, new[] { 2, 3 }, From, To);
    }

    [Fact]
    public async Task LaterHorizon_IsCappedAtOneYearFromNow()
    {
        var to = Now.AddYears(1).AddDays(-1);
        var from = to.AddHours(-3);

        var (_, call) = await SearchAsync([Matching, OverBudget, Elsewhere], from, to);

        ShouldRead(call.Matching, new[] { 1 }, from, Now.AddYears(1));
        ShouldRead(call.Others, new[] { 2, 3 }, from, to);
    }

    [Fact]
    public async Task PastRange_ReadsNoBookingsOfTheOtherRooms()
    {
        var (from, to) = (Now.AddDays(-2), Now.AddDays(-2).AddHours(3));

        var (_, call) = await SearchAsync([Matching, OverBudget, Elsewhere], from, to);

        ShouldRead(call.Matching, new[] { 1 }, from, to.AddDays(7));
        ShouldRead(call.Others, Array.Empty<int>(), from, to);
    }

    private static async Task<(AvailabilityResult Result, BlockingCall Call)> SearchAsync(
        RoomCandidate[] candidates, DateTimeOffset from, DateTimeOffset to)
    {
        var bookings = new RecordingBookingRepository();
        var service = new RoomAvailabilityService(
            new FixedRoomRepository(candidates), bookings, new InlineUnitOfWork(), new FixedClock(Now));

        var result = await service.SearchAsync(
            new AvailabilitySearch(from, to, TimeSpan.FromHours(1), 4, "HQ", 20m));

        bookings.Calls.Should().ContainSingle();
        return (result, bookings.Calls[0]);
    }

    private static void ShouldRead(BlockingWindow window, int[] roomIds, DateTimeOffset from, DateTimeOffset to)
    {
        window.RoomIds.Should().Equal(roomIds);
        window.From.Should().Be(from);
        window.To.Should().Be(to);
    }

    private sealed record BlockingCall(BlockingWindow Matching, BlockingWindow Others);

    private sealed class RecordingBookingRepository : IBookingRepository
    {
        public List<BlockingCall> Calls { get; } = [];

        public Task<IReadOnlyList<RoomBusyInterval>> GetBlockingIntervalsAsync(
            BlockingWindow first, BlockingWindow second, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            nowUtc.Should().Be(Now);
            Calls.Add(new BlockingCall(first, second));
            return Task.FromResult<IReadOnlyList<RoomBusyInterval>>([]);
        }

        public Task<Booking?> GetByIdAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<Booking?> GetForUpdateAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> HasActiveOverlapAsync(
            int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ExpirationResult> ExpireOverlappingPendingAsync(
            int roomId, DateTimeOffset start, DateTimeOffset end, DateTimeOffset nowUtc, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ExpirationResult> ExpireOverduePendingAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Booking>> GetConfirmedForRoomInRangeAsync(
            int roomId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task AddAsync(Booking booking, CancellationToken ct = default) => throw new NotSupportedException();

        public Task SaveChangesAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FixedRoomRepository(IReadOnlyList<RoomCandidate> candidates) : IRoomRepository
    {
        public Task<IReadOnlyList<RoomCandidate>> GetSearchCandidatesAsync(int minCapacity, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RoomCandidate>>(candidates.Where(c => c.Capacity >= minCapacity).ToList());

        public Task<IReadOnlyList<Room>> GetAllAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public Task<Room?> GetByIdAsync(int roomId, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(int roomId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class InlineUnitOfWork : IUnitOfWork
    {
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task ExecuteReadOnlyAsync(Func<CancellationToken, Task> work, CancellationToken ct = default) => work(ct);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
