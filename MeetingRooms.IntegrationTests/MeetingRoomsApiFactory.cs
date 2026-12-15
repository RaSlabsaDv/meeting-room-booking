using Testcontainers.PostgreSql;

namespace MeetingRooms.IntegrationTests;

// One API host on a database of its own, for one test class.
public sealed class MeetingRoomsApiFactory : ApiFactoryBase, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = CreateDatabaseContainer();

    public override string ConnectionString => _postgres.GetConnectionString();

    public Task InitializeAsync() => _postgres.StartAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
