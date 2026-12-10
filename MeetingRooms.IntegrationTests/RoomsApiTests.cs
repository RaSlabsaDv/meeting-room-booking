using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.IntegrationTests;

// Room availability is visible to any authenticated user, regardless of role, but not to anonymous callers.
public sealed class RoomsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>
{
    private const string ScheduleUrl = "/api/rooms/1/bookings?date=2030-03-01";

    [Fact]
    public async Task GetRooms_WithoutToken_Returns401()
    {
        var response = await factory.CreateClient().GetAsync("/api/rooms");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetSchedule_WithoutToken_Returns401()
    {
        var response = await factory.CreateClient().GetAsync(ScheduleUrl);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetRooms_AsRegularUser_Returns200()
    {
        var client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);

        var rooms = await client.GetFromJsonAsync<List<RoomResponse>>("/api/rooms");

        rooms.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task GetSchedule_AsRegularUser_Returns200()
    {
        var client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);

        var response = await client.GetAsync(ScheduleUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
