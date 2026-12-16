using Npgsql;

namespace MeetingRooms.IntegrationTests;

// Writes rooms and bookings straight into the database, so a test owns its rooms and can store any status.
public static class TestRooms
{
    public static async Task<int> InsertRoomAsync(
        string connectionString, string? location, int capacity, decimal? pricePerHourEur = null, bool isActive = true)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO rooms ("Name", "Capacity", "Location", "IsActive", "PricePerHourEur")
            VALUES (@name, @capacity, @location, @active, @price)
            RETURNING "Id"
            """, connection);
        command.Parameters.AddWithValue("name", $"Test room {Guid.NewGuid():N}");
        command.Parameters.AddWithValue("capacity", capacity);
        command.Parameters.AddWithValue("location", (object?)location ?? DBNull.Value);
        command.Parameters.AddWithValue("active", isActive);
        command.Parameters.AddWithValue("price", (object?)pricePerHourEur ?? DBNull.Value);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    public static async Task InsertBookingAsync(
        string connectionString, int roomId, DateTimeOffset start, DateTimeOffset end, string status = "Confirmed")
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO bookings ("RoomId", "UserId", "Title", "Start", "End", "Status")
            VALUES (@room, @user, 'Test booking', @start, @end, @status)
            """, connection);
        command.Parameters.AddWithValue("room", roomId);
        command.Parameters.AddWithValue("user", TestUsers.User1.Id);
        command.Parameters.AddWithValue("start", start.ToUniversalTime());
        command.Parameters.AddWithValue("end", end.ToUniversalTime());
        command.Parameters.AddWithValue("status", status);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task DeactivateRoomsAsync(string connectionString, IReadOnlyCollection<int> roomIds)
    {
        if (roomIds.Count == 0)
            return;

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""UPDATE rooms SET "IsActive" = false WHERE "Id" = ANY(@ids)""", connection);
        command.Parameters.AddWithValue("ids", roomIds.ToArray());
        await command.ExecuteNonQueryAsync();
    }
}
