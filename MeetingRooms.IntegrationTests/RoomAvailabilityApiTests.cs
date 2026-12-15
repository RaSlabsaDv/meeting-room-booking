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
// rooms of other tests never show up in its results, and uses its own date in 2035.
public sealed class RoomAvailabilityApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private HttpClient _client = null!;

    public async Task InitializeAsync() =>
        _client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AcceptanceExample_ReturnsEveryQuarterWhereAnHourFits_WithEndDurationAndCost()
    {
        var day = new DateOnly(2035, 1, 10);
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
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var app = factory.WithFakeTime(clock);
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var day = new DateOnly(2035, 1, 11);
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
    public async Task BookingAcrossMidnight_BlocksBothDays()
    {
        var day = new DateOnly(2035, 1, 12);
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
        var day = new DateOnly(2035, 1, 14);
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
    public async Task Results_AreOrderedByStartThenRoom()
    {
        var day = new DateOnly(2035, 1, 16);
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
        var day = new DateOnly(2035, 1, 15);
        var location = NewLocation();
        var room = await InsertRoomAsync(location, capacity: 8, pricePerHourEur: 35.50m);

        var suggestion = (await SearchAsync(_client, At(day, "09:00"), At(day, "10:00"), 45, participants: 2, location)).Results[0];
        var booking = await CreateBookingAsync(_client, suggestion.RoomId, suggestion.Start, suggestion.End);

        suggestion.CostEur.Should().Be(26.63m);
        booking.PriceEur.Should().Be(suggestion.CostEur);
    }

    [Fact]
    public async Task SearchRunsTheSameTwoQueries_ForOneRoomAndOneDay_AndForTwentyRoomsAndThirtyDays()
    {
        var counter = new CommandCounter();
        var app = factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(counter))));
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);

        var smallLocation = NewLocation();
        var smallDay = new DateOnly(2035, 4, 1);
        await InsertRoomAsync(smallLocation, capacity: 4);

        var largeLocation = NewLocation();
        var largeFrom = new DateOnly(2035, 3, 1);
        for (var r = 0; r < 20; r++)
        {
            var room = await InsertRoomAsync(largeLocation, capacity: 4, pricePerHourEur: r % 2 == 0 ? null : 10m);
            for (var d = r % 3; d < 30; d += 3)
                await InsertBookingAsync(room, At(largeFrom.AddDays(d), "10:00"), At(largeFrom.AddDays(d), "11:30"));
        }

        counter.Reset();
        var small = await SearchAsync(client, At(smallDay, "09:00"), At(smallDay.AddDays(1), "09:00"), 60, 1, smallLocation);
        var smallCommands = counter.Commands;

        counter.Reset();
        var large = await SearchAsync(client, At(largeFrom, "00:00"), At(largeFrom.AddDays(30), "00:00"), 60, 1, largeLocation);
        var largeCommands = counter.Commands;

        small.TotalCount.Should().BeGreaterThan(0);
        large.TotalCount.Should().BeGreaterThan(small.TotalCount);
        large.Results.Should().HaveCount(200, "the response is capped");

        // Two queries (rooms, then the blocking bookings of all of them), after the statement that makes the
        // transaction read-only. Nothing depends on the number of rooms, bookings or slots.
        Queries(smallCommands).Should().HaveCount(2);
        Queries(largeCommands).Should().HaveCount(2);
        largeCommands.Should().Equal(smallCommands);
        smallCommands.Should().HaveCount(3).And.Contain("SET TRANSACTION READ ONLY");
    }

    [Theory]
    [InlineData("from=2035-02-01T00:00:00Z&to=2035-03-04T00:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=20&participants=1", "DurationMinutes")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=0&participants=1", "DurationMinutes")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-03T12:00:00Z&durationMinutes=1455&participants=1", "DurationMinutes")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T10:00:00Z&durationMinutes=120&participants=1", "DurationMinutes")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&participants=1", "DurationMinutes")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T09:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from=2035-02-01T10:00:00Z&to=2035-02-01T09:00:00Z&durationMinutes=60&participants=1", "To")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=0", "Participants")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=60", "Participants")]
    [InlineData("from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1&maxBudgetEur=-1", "MaxBudgetEur")]
    [InlineData("from=2035-02-01T09:00:00&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("from=2035-02-01&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1", "From")]
    [InlineData("to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1", "From")]
    // An unencoded '+' arrives as a space, so the offset is lost and the value is rejected.
    [InlineData("from=2035-02-01T11:00:00+02:00&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1", "From")]
    public async Task InvalidQuery_Returns400(string query, string invalidParameter)
    {
        var response = await _client.GetAsync($"/api/rooms/availability?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey(invalidParameter);
    }

    [Fact]
    public async Task ThirtyDayRangeAndExplicitOffsets_AreAccepted_AndReturnedInUtc()
    {
        var from = Uri.EscapeDataString("2035-02-01T11:00:00+02:00");
        var to = Uri.EscapeDataString("2035-03-03T11:00:00+02:00");

        var response = await _client.GetAsync(
            $"/api/rooms/availability?from={from}&to={to}&durationMinutes=60&participants=1&location={NewLocation()}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<AvailabilityResponse>())!;
        body.From.Should().Be(new DateTimeOffset(2035, 2, 1, 9, 0, 0, TimeSpan.Zero));
        body.From.Offset.Should().Be(TimeSpan.Zero);
        body.TotalCount.Should().Be(0);
        body.Results.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutToken_Returns401()
    {
        var response = await factory.CreateClient().GetAsync(
            "/api/rooms/availability?from=2035-02-01T09:00:00Z&to=2035-02-01T12:00:00Z&durationMinutes=60&participants=1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<AvailabilityResponse> SearchAsync(
        HttpClient client, DateTimeOffset from, DateTimeOffset to, int durationMinutes, int participants,
        string location, decimal? maxBudgetEur = null)
    {
        var url = "/api/rooms/availability" +
                  $"?from={Uri.EscapeDataString(from.ToString("O", CultureInfo.InvariantCulture))}" +
                  $"&to={Uri.EscapeDataString(to.ToString("O", CultureInfo.InvariantCulture))}" +
                  $"&durationMinutes={durationMinutes}&participants={participants}" +
                  $"&location={Uri.EscapeDataString(location)}" +
                  (maxBudgetEur is { } budget ? $"&maxBudgetEur={budget.ToString(CultureInfo.InvariantCulture)}" : "");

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

    private Task<int> InsertRoomAsync(string location, int capacity, decimal? pricePerHourEur = null, bool isActive = true) =>
        TestRooms.InsertRoomAsync(factory.ConnectionString, location, capacity, pricePerHourEur, isActive);

    private Task InsertBookingAsync(int roomId, DateTimeOffset start, DateTimeOffset end, string status = "Confirmed") =>
        TestRooms.InsertBookingAsync(factory.ConnectionString, roomId, start, end, status);

    private static string NewLocation() => $"Search {Guid.NewGuid():N}";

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
