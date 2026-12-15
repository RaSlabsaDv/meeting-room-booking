namespace MeetingRooms.IntegrationTests;

public sealed record TestUser(int Id, string Email, string Password);

// Mirrors MeetingRooms.Persistence/Seed/UserSeed.cs.
public static class TestUsers
{
    public static readonly TestUser Admin = new(1, "admin@test.com", "Admin123!");
    public static readonly TestUser User1 = new(2, "user1@test.com", "User123!");
    public static readonly TestUser User2 = new(3, "user2@test.com", "User123!");
}
