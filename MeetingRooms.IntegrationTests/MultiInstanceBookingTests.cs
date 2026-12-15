using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.IntegrationTests;

// Two API instances on one database: the guarantee comes from PostgreSQL, not from process memory.
// Both instances run in this test process, each with its own DI container and connection pool, so state shared
// through statics would not be caught here. scripts/concurrency-test.sh against two real processes is the
// cross-process check.
// Room1 is free. Each test uses its own date in 2033.
[Collection(SharedDatabaseCollection.Name)]
public sealed class MultiInstanceBookingTests(SharedDatabaseFixture db) : IAsyncLifetime
{
    private const int FreeRoomId = 1;
    private const int Concurrency = 100;

    private HttpClient _clientA = null!;
    private HttpClient _clientB = null!;

    public async Task InitializeAsync()
    {
        _clientA = await db.InstanceA.CreateAuthenticatedClientAsync(TestUsers.User1);
        _clientB = await db.InstanceB.CreateAuthenticatedClientAsync(TestUsers.User1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task IdenticalRequests_SplitAcrossTwoInstances_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2033, 1, 10);
        var requests = Enumerable.Range(0, Concurrency)
            .Select(i => new CreateBookingRequest(FreeRoomId, $"Identical {i}", At(date, 9, 0), At(date, 10, 0)))
            .ToList();

        var results = await SendSplitAsync(requests);

        ShouldHaveExactlyOneWinner(results);
        (await db.InstanceA.CountActiveOverlapsAsync(FreeRoomId, date)).Should().Be(0);
        (await db.InstanceA.CountActiveAsync(FreeRoomId, date)).Should().Be(1);
    }

    [Fact]
    public async Task StaggeredOverlappingRequests_SplitAcrossTwoInstances_ExactlyOneSucceeds()
    {
        var date = new DateOnly(2033, 1, 11);

        // All intervals contain 09:39-09:40, while no two of them are identical.
        var requests = Enumerable.Range(0, Concurrency)
            .Select(i => new CreateBookingRequest(
                FreeRoomId, $"Staggered {i}", At(date, 8, 0).AddMinutes(i), At(date, 9, 40).AddMinutes(i)))
            .ToList();

        var results = await SendSplitAsync(requests);

        ShouldHaveExactlyOneWinner(results);
        (await db.InstanceA.CountActiveOverlapsAsync(FreeRoomId, date)).Should().Be(0);
        (await db.InstanceA.CountActiveAsync(FreeRoomId, date)).Should().Be(1);
    }

    // Even-numbered requests go to instance A, odd-numbered ones to instance B.
    private Task<(char Instance, HttpStatusCode Status)[]> SendSplitAsync(IReadOnlyList<CreateBookingRequest> requests) =>
        Concurrently.RunAsync(requests.Select((request, i) => (Func<Task<(char, HttpStatusCode)>>)(async () =>
        {
            var (instance, client) = i % 2 == 0 ? ('A', _clientA) : ('B', _clientB);
            using var response = await client.PostAsJsonAsync("/api/bookings", request);
            return (instance, response.StatusCode);
        })));

    private static void ShouldHaveExactlyOneWinner((char Instance, HttpStatusCode Status)[] results)
    {
        results.Count(r => r.Instance == 'A').Should().Be(Concurrency / 2);
        results.Count(r => r.Instance == 'B').Should().Be(Concurrency / 2);

        results
            .GroupBy(r => r.Status)
            .ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<HttpStatusCode, int>
            {
                [HttpStatusCode.Created] = 1,
                [HttpStatusCode.Conflict] = Concurrency - 1
            });
    }

    private static DateTimeOffset At(DateOnly date, int hour, int minute) =>
        new(date.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);
}
