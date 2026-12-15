using FluentAssertions;
using Npgsql;

namespace MeetingRooms.IntegrationTests;

// Holds a room lock on a connection of its own, the way a concurrent request inside the API would.
public sealed class RoomLockHolder : IAsyncDisposable
{
    // Kept as given: an open NpgsqlConnection no longer reports its password.
    private readonly string _connectionString;
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private readonly int _backendPid;

    private RoomLockHolder(string connectionString, NpgsqlConnection connection, NpgsqlTransaction transaction, int backendPid)
    {
        _connectionString = connectionString;
        _connection = connection;
        _transaction = transaction;
        _backendPid = backendPid;
    }

    public static async Task<RoomLockHolder> LockAsync(string connectionString, int roomId)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();

        await using var command = new NpgsqlCommand(
            """SELECT pg_backend_pid() FROM rooms WHERE "Id" = @id FOR NO KEY UPDATE""", connection, transaction);
        command.Parameters.AddWithValue("id", roomId);
        var pid = (int)(await command.ExecuteScalarAsync())!;

        return new RoomLockHolder(connectionString, connection, transaction, pid);
    }

    // Returns once another session waits for a lock this one holds: the deterministic sign that a request is blocked.
    public async Task WaitUntilBlockingAsync(TimeSpan timeout)
    {
        await using var probe = new NpgsqlConnection(_connectionString);
        await probe.OpenAsync();

        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*)::int FROM pg_stat_activity WHERE @pid = ANY(pg_blocking_pids(pid))", probe);
            command.Parameters.AddWithValue("pid", _backendPid);

            if ((int)(await command.ExecuteScalarAsync())! > 0)
                return;

            DateTime.UtcNow.Should().BeBefore(deadline, "a request should be waiting for the room lock by now");
            await Task.Delay(20);
        }
    }

    // Returns once at least `sessions` sessions of this database wait for a lock. Unlike WaitUntilBlockingAsync it
    // also counts a session queued behind another waiter for the same row, which PostgreSQL may report as blocked
    // by that waiter rather than by this holder.
    public async Task WaitUntilWaitingAsync(int sessions, TimeSpan timeout)
    {
        await using var probe = new NpgsqlConnection(_connectionString);
        await probe.OpenAsync();

        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT count(*)::int FROM pg_stat_activity
                WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0
                """, probe);

            if ((int)(await command.ExecuteScalarAsync())! >= sessions)
                return;

            DateTime.UtcNow.Should().BeBefore(deadline, $"{sessions} request(s) should be waiting for the room lock by now");
            await Task.Delay(20);
        }
    }

    public Task ReleaseAsync() => _transaction.RollbackAsync();

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
