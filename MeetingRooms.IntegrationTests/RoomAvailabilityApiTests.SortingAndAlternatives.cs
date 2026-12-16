using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

// Sorting, limit and alternatives of GET /api/rooms/availability.
//
// Alternatives look beyond the requested location, so a random location does not isolate those tests. Instead they
// search for 1000 participants, which no other room in this database seats, and each one deactivates its rooms when
// it ends, so no other test sees them.
public sealed partial class RoomAvailabilityApiTests
{
    private const int Crowd = 1000;

    // Five rooms in one location, for 4 participants and a 30-minute meeting between 09:00 and 10:00:
    //   A: 10 seats (surplus 6), free                      -> 09:00, 09:15, 09:30
    //   B:  5 seats (surplus 1), 20.00/h (10.00 per slot)  -> 09:00, 09:15, 09:30
    //   C:  6 seats (surplus 2), 10.00/h (5.00 per slot)   -> 09:30 (booked until 09:30)
    //   D:  5 seats (surplus 1), free                      -> 09:30 (booked until 09:30)
    //   E: 10 seats (surplus 6), free                      -> like A; only the room id tells them apart
    // D shares A's cost with a smaller surplus but starts later, so `cost` must put A's 09:00 and 09:15 before D.
    private async Task<(string Location, DateOnly Day, Dictionary<int, string> Names)> InsertSortingRoomsAsync(int dayOffset)
    {
        var day = BaseDay.AddDays(dayOffset);
        var location = NewLocation();
        var a = await InsertRoomAsync(location, capacity: 10);
        var b = await InsertRoomAsync(location, capacity: 5, pricePerHourEur: 20m);
        var c = await InsertRoomAsync(location, capacity: 6, pricePerHourEur: 10m);
        var d = await InsertRoomAsync(location, capacity: 5);
        var e = await InsertRoomAsync(location, capacity: 10);
        await InsertBookingAsync(c, At(day, "09:00"), At(day, "09:30"));
        await InsertBookingAsync(d, At(day, "09:00"), At(day, "09:30"));

        return (location, day, new Dictionary<int, string> { [a] = "A", [b] = "B", [c] = "C", [d] = "D", [e] = "E" });
    }

    [Theory]
    [InlineData("time", "A 09:00,E 09:00,B 09:00,A 09:15,E 09:15,B 09:15,D 09:30,A 09:30,E 09:30,C 09:30,B 09:30")]
    [InlineData("cost", "A 09:00,E 09:00,A 09:15,E 09:15,D 09:30,A 09:30,E 09:30,C 09:30,B 09:00,B 09:15,B 09:30")]
    [InlineData("capacityFit", "B 09:00,B 09:15,D 09:30,B 09:30,C 09:30,A 09:00,E 09:00,A 09:15,E 09:15,A 09:30,E 09:30")]
    public async Task EachSort_ReturnsItsOrder_WithTieBreakers(string sort, string expected)
    {
        var (location, day, names) = await InsertSortingRoomsAsync(dayOffset: 40);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 30, participants: 4, location, sort: sort);

        response.Sort.Should().Be(sort);
        Labels(response.Results, names).Should().Equal(expected.Split(','));
    }

    [Fact]
    public async Task Limit_CapsTheResults_ButNotTheTotal()
    {
        var (location, day, names) = await InsertSortingRoomsAsync(dayOffset: 41);

        var four = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 30, participants: 4, location, limit: 4);
        var eleven = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 30, participants: 4, location, limit: 11);
        var byDefault = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 30, participants: 4, location);

        Labels(four.Results, names).Should().Equal("A 09:00", "E 09:00", "B 09:00", "A 09:15");
        (four.Limit, four.TotalCount, four.HasMore).Should().Be((4, 11, true));
        (eleven.Results.Count, eleven.TotalCount, eleven.HasMore).Should().Be((11, 11, false));
        (byDefault.Limit, byDefault.Results.Count, byDefault.TotalCount, byDefault.HasMore).Should().Be((50, 11, 11, false));
    }

    [Theory]
    [InlineData("sort=price", "Sort")]
    [InlineData("sort=time,cost", "Sort")]
    [InlineData("limit=0", "Limit")]
    [InlineData("limit=201", "Limit")]
    [InlineData("limit=-1", "Limit")]
    [InlineData("limit=ten", "Limit")]
    public async Task InvalidSortOrLimit_Returns400(string parameter, string invalidParameter)
    {
        var query = ExpandDates("from={D}T09:00:00Z&to={D}T10:00:00Z&durationMinutes=60&participants=1");

        var response = await _client.GetAsync($"/api/rooms/availability?{query}&{parameter}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey(invalidParameter);
    }

    [Theory]
    [InlineData("COST", "cost")]
    [InlineData("capacityfit", "capacityFit")]
    [InlineData("Time", "time")]
    public async Task SortNames_IgnoreCase_AndAreEchoedInCanonicalForm(string requested, string echoed)
    {
        var day = BaseDay.AddDays(42);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, 1, NewLocation(), sort: requested);

        response.Sort.Should().Be(echoed);
    }

    // The values are sent as written, already URL-encoded.
    [Theory]
    [InlineData("", "time")]
    [InlineData("%20", "time")]
    [InlineData("%20cost%20", "cost")]
    public async Task BlankSort_IsTheDefault_AndSurroundingSpacesAreIgnored(string requested, string echoed)
    {
        var day = BaseDay.AddDays(42);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, 1, NewLocation(), sort: requested);

        response.Sort.Should().Be(echoed);
    }

    [Fact]
    public async Task LaterTime_OffersTheNearestSlotsAfterTheRange_WhenTheRangeIsFull()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(43);
        var location = NewLocation();
        var room = await rooms.AddAsync(location, Crowd);
        await InsertBookingAsync(room, At(day, "09:00"), At(day, "12:00"));

        // Starts exactly when the range ends, so it is outside the range: later times must still see it.
        await InsertBookingAsync(room, At(day, "12:00"), At(day, "12:30"));

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "12:00"), 60, Crowd, location);

        response.Results.Should().BeEmpty();
        response.TotalCount.Should().Be(0);
        response.Alternatives.Select(a => (a.Reason, a.RoomId, a.Start, a.End)).Should().Equal(
            ("LaterTime", room, At(day, "12:30"), At(day, "13:30")),
            ("LaterTime", room, At(day, "12:45"), At(day, "13:45")),
            ("LaterTime", room, At(day, "13:00"), At(day, "14:00")));
    }

    [Fact]
    public async Task LaterTime_LooksOnlyInTheSevenDaysAfterTheRange()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(44);
        var weekLater = day.AddDays(7);

        // Free again 30 minutes before the 7 days end: an hour no longer fits, so there is nothing later to offer.
        var tooLateLocation = NewLocation();
        var tooLate = await rooms.AddAsync(tooLateLocation, Crowd);
        await InsertBookingAsync(tooLate, At(day, "09:00"), At(weekLater, "11:30"));

        // Free again 90 minutes before the 7 days end: 10:30, 10:45 and 11:00 still fit, the last ending exactly then.
        var justInTimeLocation = NewLocation();
        var justInTime = await rooms.AddAsync(justInTimeLocation, Crowd);
        await InsertBookingAsync(justInTime, At(day, "09:00"), At(weekLater, "10:30"));

        var none = await SearchAsync(_client, At(day, "09:00"), At(day, "12:00"), 60, Crowd, tooLateLocation);
        var some = await SearchAsync(_client, At(day, "09:00"), At(day, "12:00"), 60, Crowd, justInTimeLocation);

        none.Alternatives.Should().BeEmpty();
        some.Alternatives.Select(a => (a.Reason, a.Start)).Should().Equal(
            ("LaterTime", At(weekLater, "10:30")), ("LaterTime", At(weekLater, "10:45")), ("LaterTime", At(weekLater, "11:00")));
    }

    [Fact]
    public async Task LaterTime_NeverLooksBeyondOneYearFromNow()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var clock = WholeSecondClock();
        var client = await factory.WithFakeTime(clock).CreateAuthenticatedClientAsync(TestUsers.User1);
        var to = clock.GetUtcNow().AddYears(1);
        var from = to.AddHours(-2);
        var location = NewLocation();
        var room = await rooms.AddAsync(location, Crowd);
        await InsertBookingAsync(room, from, to);

        var response = await SearchAsync(client, from, to, 60, Crowd, location);

        response.Results.Should().BeEmpty();
        response.Alternatives.Should().BeEmpty();
    }

    [Fact]
    public async Task LaterTime_WhenOneYearFromNowCutsTheSevenDaysShort_OffersOnlySlotsBeforeIt()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        // Starts on the previous quarter hour, so the cap falls on the grid.
        var realNow = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(realNow.AddTicks(-(realNow.UtcTicks % TimeSpan.FromMinutes(15).Ticks)));
        var client = await factory.WithFakeTime(clock).CreateAuthenticatedClientAsync(TestUsers.User1);
        var cap = clock.GetUtcNow().AddYears(1);
        var to = cap.AddDays(-1);
        var from = to.AddHours(-2);

        // Booked through the range and the day after it, except its last 75 minutes: an hour starts there at
        // cap - 75 and cap - 60 only. Without the cap, cap - 45 would be offered as a third.
        var location = NewLocation();
        var room = await rooms.AddAsync(location, Crowd);
        await InsertBookingAsync(room, from, cap.AddMinutes(-75));

        var response = await SearchAsync(client, from, to, 60, Crowd, location);

        response.Results.Should().BeEmpty();
        response.Alternatives.Select(a => (a.Reason, a.Start, a.End)).Should().Equal(
            ("LaterTime", cap.AddMinutes(-75), cap.AddMinutes(-15)),
            ("LaterTime", cap.AddMinutes(-60), cap));
    }

    [Theory]
    [InlineData("time", new[] { "OverBy1Cent", "AtTolerance" })]
    [InlineData("cost", new[] { "OverBy1Cent", "AtTolerance" })]
    [InlineData("capacityFit", new[] { "AtTolerance", "OverBy1Cent" })]
    public async Task OverBudget_OffersRoomsUpToTwentyPercentOver_InTheSelectedOrder(string sort, string[] expected)
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(45);
        var location = NewLocation();
        var names = new Dictionary<int, string>
        {
            // Budget 20.00, so the limit is 24.00. The cheaper room seats two more people than needed.
            [await rooms.AddAsync(location, Crowd + 2, pricePerHourEur: 20.01m)] = "OverBy1Cent",
            [await rooms.AddAsync(location, Crowd, pricePerHourEur: 24.00m)] = "AtTolerance",
            [await rooms.AddAsync(location, Crowd, pricePerHourEur: 24.01m)] = "BeyondTolerance"
        };

        var withBudget = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, Crowd, location, maxBudgetEur: 20m, sort: sort);
        var withoutBudget = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, Crowd, location, sort: sort);

        withBudget.Results.Should().BeEmpty();
        withBudget.Alternatives.Should().OnlyContain(a => a.Reason == "OverBudget");
        withBudget.Alternatives.Select(a => names[a.RoomId]).Should().Equal(expected);
        withBudget.Alternatives.Select(a => a.CostEur).Should().BeEquivalentTo([20.01m, 24.00m]);

        // Without a budget the same rooms are results, not alternatives.
        withoutBudget.Results.Should().HaveCount(3);
        withoutBudget.Alternatives.Should().BeEmpty();
    }

    [Fact]
    public async Task OtherLocation_OffersRoomsElsewhereWithinBudget_OnlyWhenALocationIsGiven()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(46);
        var elsewhere = NewLocation();
        var inOtherLocation = await rooms.AddAsync(elsewhere, Crowd);
        var withoutLocation = await rooms.AddAsync(null, Crowd);
        await rooms.AddAsync(elsewhere, Crowd, pricePerHourEur: 100m);
        await rooms.AddAsync(elsewhere, Crowd - 1);

        var withLocation = await SearchAsync(
            _client, At(day, "09:00"), At(day, "10:00"), 60, Crowd, NewLocation(), maxBudgetEur: 50m);
        var anyLocation = await SearchAsync(
            _client, At(day, "09:00"), At(day, "10:00"), 60, Crowd, "  ", maxBudgetEur: 50m);

        withLocation.Results.Should().BeEmpty();
        withLocation.Alternatives.Select(a => (a.Reason, a.RoomId)).Should().BeEquivalentTo(
            [("OtherLocation", inOtherLocation), ("OtherLocation", withoutLocation)]);

        // Without a location the same rooms are results, and there is no "other" location to suggest.
        anyLocation.Results.Select(r => r.RoomId).Should().BeEquivalentTo([inOtherLocation, withoutLocation]);
        anyLocation.Alternatives.Should().BeEmpty();
    }

    [Fact]
    public async Task Alternatives_AreCappedAtThreePerReason_InReasonOrder_AndNeverTooSmall()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(47);
        var location = NewLocation();
        var elsewhere = NewLocation();

        var full = await rooms.AddAsync(location, Crowd);
        await InsertBookingAsync(full, At(day, "09:00"), At(day, "12:00"));
        for (var i = 0; i < 3; i++)
        {
            await rooms.AddAsync(location, Crowd, pricePerHourEur: 11m);
            await rooms.AddAsync(elsewhere, Crowd);
            await rooms.AddAsync(elsewhere, Crowd - 1);
        }

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "12:00"), 60, Crowd, location, maxBudgetEur: 10m);

        response.Results.Should().BeEmpty();
        response.Alternatives.Should().HaveCountLessThanOrEqualTo(10);
        response.Alternatives.Select(a => a.Reason).Should().Equal(
            "LaterTime", "LaterTime", "LaterTime",
            "OverBudget", "OverBudget", "OverBudget",
            "OtherLocation", "OtherLocation", "OtherLocation");
        response.Alternatives.Should().OnlyContain(a => a.Capacity >= Crowd);
    }

    [Fact]
    public async Task Alternatives_AreEmpty_WhenAnythingMatches()
    {
        await using var rooms = new RoomScope(factory.ConnectionString);
        var day = BaseDay.AddDays(48);
        var location = NewLocation();
        var matching = await rooms.AddAsync(location, Crowd);
        await rooms.AddAsync(location, Crowd, pricePerHourEur: 11m);
        await rooms.AddAsync(NewLocation(), Crowd);

        var response = await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 60, Crowd, location, maxBudgetEur: 10m);

        response.Results.Select(r => r.RoomId).Should().Equal(matching);
        response.Alternatives.Should().BeEmpty();
    }

    private static IEnumerable<string> Labels(IEnumerable<AvailableSlotResponse> slots, Dictionary<int, string> names) =>
        slots.Select(s => $"{names[s.RoomId]} {s.Start.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)}");

    // Rooms that exist only for one test: deactivated when it ends, passed or failed.
    private sealed class RoomScope(string connectionString) : IAsyncDisposable
    {
        private readonly List<int> _ids = [];

        public async Task<int> AddAsync(string? location, int capacity, decimal? pricePerHourEur = null)
        {
            var id = await TestRooms.InsertRoomAsync(connectionString, location, capacity, pricePerHourEur);
            _ids.Add(id);
            return id;
        }

        public ValueTask DisposeAsync() => new(TestRooms.DeactivateRoomsAsync(connectionString, _ids));
    }
}
