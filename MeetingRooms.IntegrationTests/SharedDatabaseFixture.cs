using Npgsql;
using Testcontainers.PostgreSql;

namespace MeetingRooms.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class SharedDatabaseCollection : ICollectionFixture<SharedDatabaseFixture>
{
    public const string Name = "Two API instances on one database";
}

// One database and two API hosts on it, standing in for two deployed instances: each host has its own DI container,
// TimeProvider and, through a distinct Application Name, its own Npgsql connection pool. Both run in the test
// process, so they still share static state; scripts/concurrency-test.sh checks two real processes.
public sealed class SharedDatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = ApiFactoryBase.CreateDatabaseContainer();

    public ApiInstance InstanceA { get; private set; } = null!;
    public ApiInstance InstanceB { get; private set; } = null!;

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        InstanceA = new ApiInstance(WithApplicationName("meetingrooms-api-a"));
        InstanceB = new ApiInstance(WithApplicationName("meetingrooms-api-b"));

        // Started one after the other: each applies the migrations on startup.
        _ = InstanceA.Services;
        _ = InstanceB.Services;
    }

    public async Task DisposeAsync()
    {
        await InstanceA.DisposeAsync();
        await InstanceB.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private string WithApplicationName(string name) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { ApplicationName = name }.ConnectionString;

    public sealed class ApiInstance(string connectionString) : ApiFactoryBase
    {
        public override string ConnectionString => connectionString;
    }
}
