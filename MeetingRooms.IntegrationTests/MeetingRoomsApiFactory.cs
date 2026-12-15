using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Testcontainers.PostgreSql;

namespace MeetingRooms.IntegrationTests;

public sealed class MeetingRoomsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Concurrency tests open up to Npgsql's default pool size (100) per host, above PostgreSQL's default max_connections.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithCommand("-c", "max_connections=300")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development: Program.cs applies migrations (schema + seeded rooms and users) on startup.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.ConfigureTestServices(s => s.ReplaceExchangeRateProvider(new FakeExchangeRateProvider()));
    }

    public Task InitializeAsync() => _postgres.StartAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
