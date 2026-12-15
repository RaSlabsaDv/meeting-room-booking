using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace MeetingRooms.IntegrationTests;

// RB-01: booking creation stays consistent under concurrent requests.
// Room1 is free, Room2 and Room3 are paid (see RoomSeed). Each test uses its own date in 2031.
public sealed class ConcurrentBookingsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private const int FreeRoomId = 1;
    private const int PaidRoomId = 2;
    private const int OtherPaidRoomId = 3;
    private const int Concurrency = 100;

    private static readonly TimeSpan PaymentWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DatabaseResolution = TimeSpan.FromMicroseconds(1);

    private HttpClient _client = null!;

    public async Task InitializeAsync() =>
        _client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task FreeRoom_IdenticalConcurrentRequests_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2031, 1, 10);
        var requests = Enumerable.Range(0, Concurrency)
            .Select(i => Request(FreeRoomId, $"Identical {i}", At(date, 9), At(date, 10)))
            .ToList();

        var statuses = await SendConcurrentlyAsync(_client, requests);

        ShouldHaveExactlyOneWinner(statuses);
        (await CountActiveOverlapsAsync(FreeRoomId, date)).Should().Be(0);
        (await CountActiveAsync(FreeRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task FreeRoom_StaggeredOverlappingConcurrentRequests_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2031, 1, 11);

        var statuses = await SendConcurrentlyAsync(_client, StaggeredRequests(FreeRoomId, date));

        ShouldHaveExactlyOneWinner(statuses);
        (await CountActiveOverlapsAsync(FreeRoomId, date)).Should().Be(0);
        (await CountActiveAsync(FreeRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task PaidRoom_IdenticalConcurrentRequests_WithSlowRateProvider_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2031, 1, 12);
        var client = await SlowRatesClientAsync();
        var requests = Enumerable.Range(0, Concurrency)
            .Select(i => Request(PaidRoomId, $"Identical {i}", At(date, 9), At(date, 10)))
            .ToList();

        var statuses = await SendConcurrentlyAsync(client, requests);

        ShouldHaveExactlyOneWinner(statuses);
        (await CountActiveOverlapsAsync(PaidRoomId, date)).Should().Be(0);
        (await CountActiveAsync(PaidRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task PaidRoom_StaggeredOverlappingConcurrentRequests_WithSlowRateProvider_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2031, 1, 13);
        var client = await SlowRatesClientAsync();

        var statuses = await SendConcurrentlyAsync(client, StaggeredRequests(PaidRoomId, date));

        ShouldHaveExactlyOneWinner(statuses);
        (await CountActiveOverlapsAsync(PaidRoomId, date)).Should().Be(0);
        (await CountActiveAsync(PaidRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task PendingPayment_FreesSlotExactlyAtPaymentExpiry_AndIsStoredAsExpired()
    {
        // Whole seconds, because timestamptz stores microseconds and would round a tick-precise deadline.
        var startedAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var clock = new FakeTimeProvider(startedAt);
        var app = factory.WithFakeTime(clock);
        var client = await app.CreateAuthenticatedClientAsync(TestUsers.User1);
        var otherUser = await app.CreateAuthenticatedClientAsync(TestUsers.User2);
        var date = new DateOnly(2031, 1, 14);

        var first = await client.PostAsJsonAsync("/api/bookings", Request(OtherPaidRoomId, "First", At(date, 9), At(date, 10)));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var pending = (await first.Content.ReadFromJsonAsync<BookingResponse>())!;

        clock.Advance(PaymentWindow - DatabaseResolution);
        (await otherUser.PostAsJsonAsync("/api/bookings", Request(OtherPaidRoomId, "Too early", At(date, 9), At(date, 10))))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        clock.Advance(DatabaseResolution);
        (await otherUser.PostAsJsonAsync("/api/bookings", Request(OtherPaidRoomId, "On time", At(date, 9), At(date, 10))))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await GetStoredStatusAsync(pending.Id)).Should().Be("Expired");
    }

    [Fact]
    public async Task RoomLockedForLongerThanLockTimeout_Returns503()
    {
        var date = new DateOnly(2031, 1, 15);

        await using var connection = new NpgsqlConnection(ConnectionString());
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand(
            """SELECT 1 FROM rooms WHERE "Id" = @id FOR NO KEY UPDATE""", connection, transaction))
        {
            command.Parameters.AddWithValue("id", FreeRoomId);
            await command.ExecuteScalarAsync();
        }

        var response = await _client.PostAsJsonAsync("/api/bookings", Request(FreeRoomId, "Blocked", At(date, 9), At(date, 10)));

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        await transaction.RollbackAsync();
        (await CountActiveAsync(FreeRoomId, date)).Should().Be(0);
    }

    [Fact]
    public async Task ExclusionConstraint_RejectsOverlappingRowsWrittenAroundTheService()
    {
        var date = new DateOnly(2031, 1, 16);
        await InsertRawAsync(FreeRoomId, At(date, 9), At(date, 10), "Confirmed");

        // Back-to-back is legal ('[)'), and inactive statuses do not count.
        await InsertRawAsync(FreeRoomId, At(date, 10), At(date, 11), "Confirmed");
        await InsertRawAsync(FreeRoomId, At(date, 9), At(date, 10), "Cancelled");

        var overlapping = () => InsertRawAsync(FreeRoomId, At(date, 9).AddMinutes(30), At(date, 10).AddMinutes(30), "PendingPayment");

        (await overlapping.Should().ThrowAsync<PostgresException>())
            .Which.ConstraintName.Should().Be("ex_bookings_room_no_overlap");
    }

    // All intervals contain 09:39-09:40, while no two of them are identical.
    private static List<CreateBookingRequest> StaggeredRequests(int roomId, DateOnly date) =>
        Enumerable.Range(0, Concurrency)
            .Select(i => Request(
                roomId, $"Staggered {i}", At(date, 8).AddMinutes(i), At(date, 9).AddMinutes(40 + i)))
            .ToList();

    // All requests wait on one gate, so they reach the API together.
    private static async Task<HttpStatusCode[]> SendConcurrentlyAsync(HttpClient client, IReadOnlyList<CreateBookingRequest> requests)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = requests
            .Select(async request =>
            {
                await gate.Task;
                using var response = await client.PostAsJsonAsync("/api/bookings", request);
                return response.StatusCode;
            })
            .ToArray();

        gate.SetResult();
        return await Task.WhenAll(tasks);
    }

    private static void ShouldHaveExactlyOneWinner(HttpStatusCode[] statuses) =>
        statuses
            .GroupBy(s => s)
            .ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<HttpStatusCode, int>
            {
                [HttpStatusCode.Created] = 1,
                [HttpStatusCode.Conflict] = statuses.Length - 1
            });

    // Paid-room requests go through the exchange-rate provider (USD is not EUR) with an artificial delay.
    private Task<HttpClient> SlowRatesClientAsync() =>
        factory
            .WithExchangeRates(new FakeExchangeRateProvider { Delay = TimeSpan.FromMilliseconds(200) })
            .CreateAuthenticatedClientAsync(TestUsers.User1);

    private static CreateBookingRequest Request(int roomId, string title, DateTimeOffset start, DateTimeOffset end) =>
        roomId == FreeRoomId
            ? new(roomId, title, start, end)
            : new(roomId, title, start, end, Amount: 1000m, Currency: "USD");

    private static DateTimeOffset At(DateOnly date, int hour) =>
        new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    // Pairs of bookings in the room on that day that hold the room at the same instant. Must always be 0.
    private async Task<int> CountActiveOverlapsAsync(int roomId, DateOnly date)
    {
        var (dayStart, dayEnd) = Day(date);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM bookings a
            JOIN bookings b
              ON a."RoomId" = b."RoomId"
             AND a."Id" < b."Id"
             AND tstzrange(a."Start", a."End", '[)') && tstzrange(b."Start", b."End", '[)')
            WHERE a."RoomId" = {roomId}
              AND a."Status" IN ('Confirmed', 'PendingPayment')
              AND b."Status" IN ('Confirmed', 'PendingPayment')
              AND a."Start" < {dayEnd} AND a."End" > {dayStart}
            """).SingleAsync();
    }

    private async Task<int> CountActiveAsync(int roomId, DateOnly date)
    {
        var (dayStart, dayEnd) = Day(date);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM bookings
            WHERE "RoomId" = {roomId}
              AND "Status" IN ('Confirmed', 'PendingPayment')
              AND "Start" < {dayEnd} AND "End" > {dayStart}
            """).SingleAsync();
    }

    private async Task<string> GetStoredStatusAsync(int bookingId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Database
            .SqlQuery<string>($"""SELECT "Status" AS "Value" FROM bookings WHERE "Id" = {bookingId}""")
            .SingleAsync();
    }

    private async Task InsertRawAsync(int roomId, DateTimeOffset start, DateTimeOffset end, string status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO bookings ("RoomId", "UserId", "Title", "Start", "End", "Status")
            VALUES ({roomId}, {TestUsers.User1.Id}, 'Raw insert', {start}, {end}, {status})
            """);
    }

    private string ConnectionString()
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetConnectionString()!;
    }

    private static (DateTimeOffset Start, DateTimeOffset End) Day(DateOnly date)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return (start, start.AddDays(1));
    }
}
