using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Testcontainers.PostgreSql;

namespace MeetingRooms.IntegrationTests;

// Settings shared by every test host.
public abstract class ApiFactoryBase : WebApplicationFactory<Program>
{
    public abstract string ConnectionString { get; }

    // Concurrency tests open up to Npgsql's default pool size (100) per host, above PostgreSQL's default max_connections.
    public static PostgreSqlContainer CreateDatabaseContainer() =>
        new PostgreSqlBuilder("postgres:17-alpine")
            .WithCommand("-c", "max_connections=300")
            .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development: Program.cs applies migrations (schema + seeded rooms and users) on startup.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);

        // Off unless a test turns it on, so tests see only the expiration done under the room lock.
        builder.UseSetting("Booking:ExpirationJobEnabled", "false");

        builder.ConfigureTestServices(s => s.ReplaceExchangeRateProvider(new FakeExchangeRateProvider()));
    }
}
