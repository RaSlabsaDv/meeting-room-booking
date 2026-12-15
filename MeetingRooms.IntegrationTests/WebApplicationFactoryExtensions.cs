using System.Net.Http.Headers;
using System.Net.Http.Json;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace MeetingRooms.IntegrationTests;

public static class WebApplicationFactoryExtensions
{
    // A host on the same database whose TimeProvider is the given fake clock.
    // Log in before advancing the clock: JwtBearer checks token lifetimes against the real clock.
    public static WebApplicationFactory<Program> WithFakeTime(
        this WebApplicationFactory<Program> factory, FakeTimeProvider clock) =>
        factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));

    // A host on the same database that also writes its logs to the given provider.
    public static WebApplicationFactory<Program> WithLogCapture(
        this WebApplicationFactory<Program> factory, CapturingLoggerProvider logs) =>
        factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(logs)));

    // A host on the same database whose exchange rates come from the given fake.
    public static WebApplicationFactory<Program> WithExchangeRates(
        this WebApplicationFactory<Program> factory, FakeExchangeRateProvider rates) =>
        factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.ReplaceExchangeRateProvider(rates)));

    public static IServiceCollection ReplaceExchangeRateProvider(
        this IServiceCollection services, FakeExchangeRateProvider rates)
    {
        services.RemoveAll<IExchangeRateProvider>();
        return services.AddSingleton<IExchangeRateProvider>(rates);
    }

    public static async Task<HttpClient> CreateAuthenticatedClientAsync(
        this WebApplicationFactory<Program> factory, TestUser user)
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
