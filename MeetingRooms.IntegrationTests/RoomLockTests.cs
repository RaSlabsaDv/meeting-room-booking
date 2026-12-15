using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;
using Npgsql;

namespace MeetingRooms.IntegrationTests;

// The room lock is per room and is taken only by requests allowed to change the room's schedule.
// Each test inserts its own free rooms, so it never contends with seeded rooms or other tests.
// Each wait is bounded by StepTimeout. A request is kept blocked on a room lock for at most two of them (until it is
// seen waiting, then one more request), 4 s in all, well inside lock_timeout (5 s): the blocked request is never
// answered 503 before the test releases the lock, and a request stuck on a lock fails its wait instead.
[Collection(SharedDatabaseCollection.Name)]
public sealed class RoomLockTests(SharedDatabaseFixture db) : IAsyncLifetime
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(2);

    private HttpClient _owner = null!;
    private HttpClient _otherUser = null!;

    public async Task InitializeAsync()
    {
        _owner = await db.InstanceA.CreateAuthenticatedClientAsync(TestUsers.User1);
        _otherUser = await db.InstanceA.CreateAuthenticatedClientAsync(TestUsers.User2);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task BookingInAnotherRoom_ProceedsWhileARoomIsLocked_AndTheLockedRoomWaitsForRelease()
    {
        var roomA = await InsertFreeRoomAsync();
        var roomB = await InsertFreeRoomAsync();
        var date = new DateOnly(2033, 2, 10);

        await using var lockOnA = await RoomLockHolder.LockAsync(db.ConnectionString, roomA);

        // A request for room A is inside the API, waiting for room A's lock while holding whatever it took before.
        var inRoomA = _owner.PostAsJsonAsync("/api/bookings", Request(roomA, date));
        await lockOnA.WaitUntilBlockingAsync(StepTimeout);

        // So a request for room B can only complete if nothing it needs is shared with room A.
        var inRoomB = await _owner.PostAsJsonAsync("/api/bookings", Request(roomB, date)).WaitAsync(StepTimeout);
        inRoomB.StatusCode.Should().Be(HttpStatusCode.Created);
        inRoomA.IsCompleted.Should().BeFalse();

        await lockOnA.ReleaseAsync();

        (await inRoomA.WaitAsync(StepTimeout)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CancelByNonOwner_Returns403_WithoutWaitingForTheRoomLock()
    {
        var room = await InsertFreeRoomAsync();
        var booking = await CreateBookingAsync(_owner, Request(room, new DateOnly(2033, 2, 11)));

        await using var lockOnRoom = await RoomLockHolder.LockAsync(db.ConnectionString, room);

        var byOtherUser = await _otherUser.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null).WaitAsync(StepTimeout);
        byOtherUser.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // The lock was really held: the owner's cancellation waits for it.
        var byOwner = _owner.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);
        await lockOnRoom.WaitUntilBlockingAsync(StepTimeout);
        byOwner.IsCompleted.Should().BeFalse();

        await lockOnRoom.ReleaseAsync();

        (await byOwner.WaitAsync(StepTimeout)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static CreateBookingRequest Request(int roomId, DateOnly date) =>
        new(roomId, $"Room {roomId} {date:yyyy-MM-dd}",
            new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
            new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    private static async Task<BookingResponse> CreateBookingAsync(HttpClient client, CreateBookingRequest request)
    {
        var response = await client.PostAsJsonAsync("/api/bookings", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    private async Task<int> InsertFreeRoomAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO rooms ("Name", "Capacity", "Location", "IsActive", "PricePerHourEur")
            VALUES (@name, 4, 'Test floor', true, NULL)
            RETURNING "Id"
            """, connection);
        command.Parameters.AddWithValue("name", $"Test room {Guid.NewGuid():N}");
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
