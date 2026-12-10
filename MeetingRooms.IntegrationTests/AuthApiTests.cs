using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.IntegrationTests;

// Uses the seeded users: admin@test.com / Admin123!, userN@test.com / User123!
public sealed class AuthApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Login_WithValidCredentials_Returns200AndToken()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("user1@test.com", "User123!"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        login.Should().NotBeNull();
        login!.AccessToken.Should().NotBeNullOrWhiteSpace();
        login.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Login_EmailIsCaseInsensitive_Returns200()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("  User1@Test.com ", "User123!"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_WithWrongPassword_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("user1@test.com", "wrong-password"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_WithUnknownEmail_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("nobody@test.com", "User123!"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_WithEmptyPassword_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("user1@test.com", ""));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Token_IsAcceptedAndIdentifiesUser_WhenCreatingBooking()
    {
        var login = await (await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("user2@test.com", "User123!")))
            .Content.ReadFromJsonAsync<LoginResponse>();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
        {
            Content = JsonContent.Create(new CreateBookingRequest(
                1,
                "Auth smoke test",
                new DateTimeOffset(2030, 2, 1, 9, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2030, 2, 1, 10, 0, 0, TimeSpan.Zero)))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}
