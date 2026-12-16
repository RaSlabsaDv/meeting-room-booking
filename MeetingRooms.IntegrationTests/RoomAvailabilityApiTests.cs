using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Enums;
using MeetingRooms.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

// GET /api/rooms/availability. Each test inserts its rooms into a location of its own, so the seed rooms and the
// rooms of other tests never show up in its results. Searches must end within a year from now, so dates are relative
// to today: each test uses its own day after BaseDay.
public sealed partial class RoomAvailabilityApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private static readonly DateOnly BaseDay = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

    private HttpClient _client = null!;

    public async Task InitializeAsync() =>
        _client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AcceptanceExample_ReturnsEveryQuarterWhereAnHourFits_WithEndDurationAndCost()
    {
        var day = BaseDay.AddDays(1);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 10, pricePerHourEur: 20.00m);
        await InsertBookingAsync(room, At(day, "10:00"), At(day, "11:00"));
        await InsertBookingAsync(room, At(day, "12:00"), At(day, "13:30"));

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "15:00"), 60, participants: 6, location);

        response.TotalCount.Should().Be(5);
        StartTimes(response).Should().Equal("09:00", "11:00", "13:30", "13:45", "14:00");
        response.Results.Should().AllSatisfy(slot =>
        {
            slot.RoomId.Should().Be(room);
            slot.Capacity.Should().Be(10);
            slot.Location.Should().Be(location);
            slot.End.Should().Be(slot.Start.AddMinutes(60));
            slot.DurationMinutes.Should().Be(60);
            slot.CostEur.Should().Be(20.00m);
            slot.IsPaid.Should().BeTrue();
        });
    }

    [Fact]
    public async Task PendingPaymentBlocksUntilItsWindowEnds_AndExpiredCancelledAndFailedNeverBlock()
    {
        var clock = WholeSecondClock();
        var app = factory.WithFakeTime(clock);
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var day = BaseDay.AddDays(2);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 10, pricePerHourEur: 20.00m);

        // A real PendingPayment, created through the API with a 15-minute payment window.
        var pending = await CreateBookingAsync(client, room, At(day, "10:00"), At(day, "11:00"));
        await InsertBookingAsync(room, At(day, "12:00"), At(day, "13:00"), "Expired");
        await InsertBookingAsync(room, At(day, "13:00"), At(day, "14:00"), "Cancelled");
        await InsertBookingAsync(room, At(day, "14:00"), At(day, "15:00"), "PaymentFailed");

        var whilePending = await SearchAsync(client, At(day, "09:00"), At(day, "16:00"), 60, participants: 1, location);

        whilePending.Results.Should().NotContain(s => s.Start < At(day, "11:00") && At(day, "10:00") < s.End);
        StartTimes(whilePending).Should().Equal(["09:00", .. Quarters("11:00", "15:00")]);

        clock.Advance(TimeSpan.FromMinutes(16));
        var afterWindow = await SearchAsync(client, At(day, "09:00"), At(day, "16:00"), 60, participants: 1, location);

        StartTimes(afterWindow).Should().Equal(Quarters("09:00", "15:00"));
        (await factory.GetBookingAsync(pending.Id)).Status.Should().Be(BookingStatus.PendingPayment, "search must not change stored state");
    }

    [Fact]
    public async Task PendingPayment_StopsBlockingExactlyAtPaymentExpiresAt()
    {
        var clock = WholeSecondClock();
        var app = factory.WithFakeTime(clock);
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var day = BaseDay.AddDays(3);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 10, pricePerHourEur: 20.00m);
        var pending = await CreateBookingAsync(client, room, At(day, "10:00"), At(day, "11:00"));

        // timestamptz stores microseconds, so one microsecond is the smallest step the database can tell apart.
        clock.SetUtcNow(pending.PaymentExpiresAt!.Value - TimeSpan.FromMicroseconds(1));
        var justBefore = await SearchAsync(client, At(day, "10:00"), At(day, "11:00"), 60, participants: 1, location);

        clock.SetUtcNow(pending.PaymentExpiresAt!.Value);
        var atDeadline = await SearchAsync(client, At(day, "10:00"), At(day, "11:00"), 60, participants: 1, location);

        justBefore.Results.Should().BeEmpty();
        StartTimes(atDeadline).Should().Equal("10:00");
    }

    [Fact]
    public async Task NowAfterFrom_NoSlotStartsBeforeTheNextQuarterAfterNow()
    {
        var day = BaseDay.AddDays(4);
        var clock = WholeSecondClock();

        // Log in before moving the clock: the token's lifetime is checked against the real clock.
        var client = await factory.WithFakeTime(clock).CreateAuthenticatedClientAsync(TestUsers.User1);
        clock.SetUtcNow(At(day, "10:05"));
        var location = NewLocation();
        await InsertRoomAsync(location, capacity: 4);

        var response = await SearchAsync(client, At(day, "09:00"), At(day, "12:00"), 60, participants: 1, location);

        StartTimes(response).Should().Equal("10:15", "10:30", "10:45", "11:00");
    }

    [Fact]
    public async Task BookingAcrossMidnight_BlocksBothDays()
    {
        var day = BaseDay.AddDays(5);
        var nextDay = day.AddDays(1);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 4);
        await InsertBookingAsync(room, At(day, "23:00"), At(nextDay, "01:00"));

        var response = await SearchAsync(_client, At(day, "22:00"), At(nextDay, "02:00"), 60, participants: 2, location);

        response.Results.Select(s => (s.Start, s.End)).Should().Equal(
            (At(day, "22:00"), At(day, "23:00")),
            (At(nextDay, "01:00"), At(nextDay, "02:00")));
    }

    [Fact]
    public async Task TooSmallOverBudgetElsewhereAndInactiveRooms_AreExcluded()
    {
        var day = BaseDay.AddDays(7);
        var location = NewLocation();
        var free = await InsertRoomAsync(location, capacity: 10);
        var cheap = await InsertRoomAsync(location, capacity: 5, pricePerHourEur: 25.00m);
        var atBudget = await InsertRoomAsync(location, capacity: 10, pricePerHourEur: 30.00m);
        await InsertRoomAsync(location, capacity: 4);
        await InsertRoomAsync(location, capacity: 10, pricePerHourEur: 30.01m);
        await InsertRoomAsync(NewLocation(), capacity: 10);
        await InsertRoomAsync(location, capacity: 10, isActive: false);

        // The location matches ignoring case and surrounding spaces; the budget includes its limit.
        var response = await SearchAsync(
            _client, At(day, "09:00"), At(day, "10:00"), 60, participants: 5, $"  {location.ToUpperInvariant()} ", maxBudgetEur: 30m);

        response.Results.Select(s => (s.RoomId, s.CostEur, s.IsPaid)).Should().BeEquivalentTo(
        [
            (free, 0.00m, false),
            (cheap, 25.00m, true),
            (atBudget, 30.00m, true)
        ]);
    }

    [Fact]
    public async Task BlankLocation_MeansAnyLocation()
    {
        var day = BaseDay.AddDays(8);
        var inOne = await InsertRoomAsync(NewLocation(), capacity: 4);
        var inAnother = await InsertRoomAsync(NewLocation(), capacity: 4);
        var withoutLocation = await InsertRoomAsync(null, capacity: 4);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, participants: 1, location: "   ");

        response.Results.Select(s => s.RoomId).Should().Contain([inOne, inAnother, withoutLocation]);
    }

    [Fact]
    public async Task RoomWithoutLocation_IsExcludedWhenALocationIsGiven()
    {
        var day = BaseDay.AddDays(9);
        var location = NewLocation();
        var located = await InsertRoomAsync(location, capacity: 4);
        await InsertRoomAsync(null, capacity: 4);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, participants: 1, location);

        response.Results.Select(s => s.RoomId).Should().Equal(located);
    }

    [Fact]
    public async Task ZeroBudget_ReturnsOnlyFreeRooms()
    {
        var day = BaseDay.AddDays(10);
        var location = NewLocation();
        var free = await InsertRoomAsync(location, capacity: 4);
        await InsertRoomAsync(location, capacity: 4, pricePerHourEur: 1.00m);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, participants: 1, location, maxBudgetEur: 0m);

        response.Results.Select(s => (s.RoomId, s.CostEur, s.IsPaid)).Should().Equal((free, 0m, false));
    }

    [Fact]
    public async Task Results_AreOrderedByStartThenRoom()
    {
        var day = BaseDay.AddDays(11);
        var location = NewLocation();
        var first = await InsertRoomAsync(location, capacity: 4);
        var second = await InsertRoomAsync(location, capacity: 4);
        await InsertBookingAsync(first, At(day, "09:00"), At(day, "09:30"));

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 30, participants: 1, location);

        response.Results.Select(s => (s.RoomId, s.Start.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture))).Should().Equal(
            (second, "09:00"), (second, "09:15"), (first, "09:30"), (second, "09:30"));
    }

    [Fact]
    public async Task BookingASuggestedSlot_IsChargedTheSuggestedCost()
    {
        var day = BaseDay.AddDays(12);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 8, pricePerHourEur: 35.50m);

        var suggestion = (await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 45, participants: 2, location)).Results[0];
        var booking = await CreateBookingAsync(_client, suggestion.RoomId, suggestion.Start, suggestion.End);

        suggestion.CostEur.Should().Be(26.63m);
        booking.PriceEur.Should().Be(suggestion.CostEur);
    }

    [Fact]
    public async Task TwentyRoomsOverThirtyDays_EachSortReturnsTheBruteForceOrder_AndTheExactTotal_WithTwoQueries()
    {
        var counter = new CommandCounter();
        var app = factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(counter))));
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);

        var smallLocation = NewLocation();
        var smallDay = BaseDay.AddDays(20);
        await InsertRoomAsync(smallLocation, capacity: 4);

        // Costs (0 or 10.00) and capacities (4 to 7) vary, so every sort key matters.
        var largeLocation = NewLocation();
        var largeFrom = BaseDay.AddDays(100);
        var rooms = new List<(int Id, decimal Cost, int Surplus, List<(DateTimeOffset Start, DateTimeOffset End)> Busy)>();
        for (var r = 0; r < 20; r++)
        {
            var capacity = 4 + r % 4;
            var paid = r % 2 == 1;
            var room = await InsertRoomAsync(largeLocation, capacity, pricePerHourEur: paid ? 10m : null);
            var busy = new List<(DateTimeOffset, DateTimeOffset)>();
            for (var d = r % 3; d < 30; d += 3)
            {
                var (start, end) = (At(largeFrom.AddDays(d), "10:00"), At(largeFrom.AddDays(d), "11:30"));
                await InsertBookingAsync(room, start, end);
                busy.Add((start, end));
            }

            rooms.Add((room, paid ? 10.00m : 0m, capacity - 1, busy));
        }

        counter.Reset();
        var small = await SearchAsync(client, At(smallDay, "09:00"), At(smallDay.AddDays(1), "09:00"), 60, 1, smallLocation);
        var smallCommands = counter.Commands;
        small.TotalCount.Should().Be(93);

        // Expected by brute force, independently of FreeSlotFinder and SlotMerge: every quarter of every room, kept if
        // an hour from there fits before `to` and overlaps none of that room's bookings.
        var (from, to) = (At(largeFrom, "00:00"), At(largeFrom.AddDays(30), "00:00"));
        var all = rooms
            .SelectMany(room => Enumerable.Range(0, (int)((to - from).TotalMinutes / 15))
                .Select(i => from.AddMinutes(15 * i))
                .Where(start => start.AddHours(1) <= to && !room.Busy.Any(b => b.Start < start.AddHours(1) && start < b.End))
                .Select(start => (Start: start, room.Id, room.Cost, room.Surplus)))
            .ToList();

        var expectedBySort = new Dictionary<string, List<(DateTimeOffset Start, int RoomId)>>
        {
            ["time"] = all.OrderBy(x => x.Start).ThenBy(x => x.Cost).ThenBy(x => x.Surplus).ThenBy(x => x.Id).Select(x => (x.Start, x.Id)).ToList(),
            ["cost"] = all.OrderBy(x => x.Cost).ThenBy(x => x.Start).ThenBy(x => x.Surplus).ThenBy(x => x.Id).Select(x => (x.Start, x.Id)).ToList(),
            ["capacityFit"] = all.OrderBy(x => x.Surplus).ThenBy(x => x.Start).ThenBy(x => x.Cost).ThenBy(x => x.Id).Select(x => (x.Start, x.Id)).ToList()
        };

        foreach (var (sort, expected) in expectedBySort)
        {
            counter.Reset();
            var large = await SearchAsync(client, from, to, 60, 1, largeLocation, sort: sort, limit: 200);

            large.Sort.Should().Be(sort);
            large.TotalCount.Should().Be(all.Count);
            large.HasMore.Should().BeTrue();
            large.Results.Select(s => (s.Start, s.RoomId)).Should().Equal(expected.Take(200), $"sort={sort}");
            large.Results.Select(s => s.RoomId).Distinct().Should().HaveCountGreaterThan(1);
            large.Alternatives.Should().BeEmpty();

            // Two queries (rooms, then the blocking bookings of all of them), after the statement that makes the
            // transaction read-only. Nothing depends on the number of rooms, bookings, slots or the sort.
            Queries(counter.Commands).Should().HaveCount(2);
            counter.Commands.Should().Equal(smallCommands);
        }

        // The default limit returns the first 50 of the same order, and the same total.
        var defaultLimit = await SearchAsync(client, from, to, 60, 1, largeLocation);
        defaultLimit.Limit.Should().Be(50);
        defaultLimit.Results.Select(s => (s.Start, s.RoomId)).Should().Equal(expectedBySort["time"].Take(50));
        defaultLimit.TotalCount.Should().Be(all.Count);

        // With alternatives in play (nothing matches in a fully booked room) the queries stay the same.
        var fullLocation = NewLocation();
        var fullRoom = await InsertRoomAsync(fullLocation, capacity: 4);
        await InsertBookingAsync(fullRoom, At(smallDay, "09:00"), At(smallDay, "17:00"));
        counter.Reset();
        var withAlternatives = await SearchAsync(client, At(smallDay, "09:00"), At(smallDay, "17:00"), 60, 1, fullLocation);

        withAlternatives.TotalCount.Should().Be(0);
        withAlternatives.Alternatives.Should().NotBeEmpty();
        counter.Commands.Should().Equal(smallCommands);
        smallCommands.Should().HaveCount(3).And.Contain("SET TRANSACTION READ ONLY");
    }

    // {D} is BaseDay; {D2}, {D30} and {D31} are that many days later; {FAR} is more than a year from now.
    [Theory]
    [InlineData("from={D}T00:00:00Z&to={D31}T00:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=20&participants=1", "DurationMinutes")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=0&participants=1", "DurationMinutes")]
    [InlineData("from={D}T09:00:00Z&to={D2}T12:00:00Z&durationMinutes=1455&participants=1", "DurationMinutes")]
    [InlineData("from={D}T09:00:00Z&to={D}T10:00:00Z&durationMinutes=120&participants=1", "DurationMinutes")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&participants=1", "DurationMinutes")]
    [InlineData("from={D}T09:00:00Z&to={D}T09:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from={D}T10:00:00Z&to={D}T09:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=60&participants=0", "Participants")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=60", "Participants")]
    [InlineData("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=60&participants=1&maxBudgetEur=-1", "MaxBudgetEur")]
    [InlineData("from={D}T09:00:00&to={D}T12:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("from={D}&to={D}T12:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("to={D}T12:00:00Z&durationMinutes=60&participants=1", "From")]
    // An unencoded '+' arrives as a space, so the offset is lost and the value is rejected.
    [InlineData("from={D}T11:00:00+02:00&to={D}T12:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("from=1999-12-31T23:00:00Z&to=2000-01-01T01:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("from={FAR}T09:00:00Z&to={FAR}T10:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from=9999-12-31T23:00:00Z&to=9999-12-31T23:59:00Z&durationMinutes=15&participants=1", "To")]
    public async Task InvalidQuery_Returns400(string query, string invalidParameter)
    {
        var response = await _client.GetAsync($"/api/rooms/availability?{ExpandDates(query)}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey(invalidParameter);
    }

    [Fact]
    public async Task LocationLongerThan200CharactersAfterTrimming_Returns400_AndSurroundingSpacesDoNotCount()
    {
        var query = ExpandDates("from={D}T09:00:00Z&to={D}T10:00:00Z&durationMinutes=60&participants=1");

        var tooLong = await _client.GetAsync($"/api/rooms/availability?{query}&location={new string('x', 201)}");
        var padded = await _client.GetAsync(
            $"/api/rooms/availability?{query}&location={Uri.EscapeDataString($"  {new string('x', 200)}  ")}");

        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooLong.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey("Location");
        padded.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EarliestFromAndLatestTo_AreAccepted_AndOneMinuteBeyondIsRejected()
    {
        var clock = WholeSecondClock();
        var client = await factory.WithFakeTime(clock).CreateAuthenticatedClientAsync(TestUsers.User1);
        var latestTo = clock.GetUtcNow().AddYears(1);

        var earliest = await client.GetAsync(
            "/api/rooms/availability?from=2000-01-01T00:00:00Z&to=2000-01-01T01:00:00Z&durationMinutes=60&participants=1");
        var latest = await client.GetAsync(Url(latestTo.AddDays(-1), latestTo));
        var beyond = await client.GetAsync(Url(latestTo.AddDays(-1), latestTo.AddMinutes(1)));

        // The earliest range is long past, so nothing is offered, but the request itself is valid.
        earliest.StatusCode.Should().Be(HttpStatusCode.OK);
        (await earliest.Content.ReadFromJsonAsync<AvailabilityResponse>())!.Results.Should().BeEmpty();
        latest.StatusCode.Should().Be(HttpStatusCode.OK);
        beyond.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await beyond.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey("To");

        static string Url(DateTimeOffset from, DateTimeOffset to) =>
            $"/api/rooms/availability?from={Iso(from)}&to={Iso(to)}&durationMinutes=60&participants=1&location={NewLocation()}";
    }

    [Fact]
    public async Task ThirtyDayRangeAndExplicitOffsets_AreAccepted_AndReturnedInUtc()
    {
        var from = Uri.EscapeDataString($"{BaseDay:yyyy-MM-dd}T11:00:00+02:00");
        var to = Uri.EscapeDataString($"{BaseDay.AddDays(30):yyyy-MM-dd}T11:00:00+02:00");

        var response = await _client.GetAsync(
            $"/api/rooms/availability?from={from}&to={to}&durationMinutes=60&participants=1&location={NewLocation()}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<AvailabilityResponse>())!;
        body.From.Should().Be(At(BaseDay, "09:00"));
        body.From.Offset.Should().Be(TimeSpan.Zero);
        body.TotalCount.Should().Be(0);
        body.Results.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutToken_Returns401()
    {
        var response = await factory.CreateClient().GetAsync(
            $"/api/rooms/availability?{ExpandDates("from={D}T09:00:00Z&to={D}T12:00:00Z&durationMinutes=60&participants=1")}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<AvailabilityResponse> SearchAsync(
        HttpClient client, DateTimeOffset from, DateTimeOffset to, int durationMinutes, int participants,
        string location, decimal? maxBudgetEur = null, string? sort = null, int? limit = null)
    {
        var url = "/api/rooms/availability" +
                  $"?from={Iso(from)}&to={Iso(to)}" +
                  $"&durationMinutes={durationMinutes}&participants={participants}" +
                  $"&location={Uri.EscapeDataString(location)}" +
                  (maxBudgetEur is { } budget ? $"&maxBudgetEur={budget.ToString(CultureInfo.InvariantCulture)}" : "") +
                  (sort is null ? "" : $"&sort={sort}") +
                  (limit is null ? "" : $"&limit={limit}");

        var response = await client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<AvailabilityResponse>())!;
    }

    private static async Task<BookingResponse> CreateBookingAsync(
        HttpClient client, int roomId, DateTimeOffset start, DateTimeOffset end)
    {
        var response = await client.PostAsJsonAsync("/api/bookings",
            new CreateBookingRequest(roomId, "Found by search", start, end, Amount: 1000m, Currency: "EUR"));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    private Task<int> InsertRoomAsync(string? location, int capacity, decimal? pricePerHourEur = null, bool isActive = true) =>
        TestRooms.InsertRoomAsync(factory.ConnectionString, location, capacity, pricePerHourEur, isActive);

    private Task InsertBookingAsync(int roomId, DateTimeOffset start, DateTimeOffset end, string status = "Confirmed") =>
        TestRooms.InsertBookingAsync(factory.ConnectionString, roomId, start, end, status);

    // Whole seconds, because timestamptz stores microseconds and would round a tick-precise deadline.
    private static FakeTimeProvider WholeSecondClock() =>
        new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    private static string NewLocation() => $"Search {Guid.NewGuid():N}";

    private static string Iso(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToString("O", CultureInfo.InvariantCulture));

    private static string ExpandDates(string query) => query
        .Replace("{D}", $"{BaseDay:yyyy-MM-dd}")
        .Replace("{D2}", $"{BaseDay.AddDays(2):yyyy-MM-dd}")
        .Replace("{D30}", $"{BaseDay.AddDays(30):yyyy-MM-dd}")
        .Replace("{D31}", $"{BaseDay.AddDays(31):yyyy-MM-dd}")
        .Replace("{FAR}", $"{DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1).AddDays(30):yyyy-MM-dd}");

    private static DateTimeOffset At(DateOnly day, string time) =>
        new(day.ToDateTime(TimeOnly.Parse(time, CultureInfo.InvariantCulture)), TimeSpan.Zero);

    private static IEnumerable<string> StartTimes(AvailabilityResponse response) =>
        response.Results.Select(s => s.Start.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture));

    // Every quarter hour from first to last, inclusive.
    private static IEnumerable<string> Quarters(string first, string last)
    {
        for (var t = TimeOnly.Parse(first, CultureInfo.InvariantCulture);
             t <= TimeOnly.Parse(last, CultureInfo.InvariantCulture);
             t = t.AddMinutes(15))
            yield return t.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private static IEnumerable<string> Queries(IEnumerable<string> commands) =>
        commands.Where(c => c.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase));
}
