using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.IntegrationTests;

// Each test uses room 1 and its own future UTC date, so tests sharing one database don't affect each other.
// _client is logged in as User1; _otherUser and _admin are used for ownership checks.
public sealed class BookingsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>, IAsyncLifetime
{
    private const int RoomId = 1;

    private HttpClient _client = null!;
    private HttpClient _otherUser = null!;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        _client = await factory.CreateAuthenticatedClientAsync(TestUsers.User1);
        _otherUser = await factory.CreateAuthenticatedClientAsync(TestUsers.User2);
        _admin = await factory.CreateAuthenticatedClientAsync(TestUsers.Admin);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CreateBooking_WithValidRequest_Returns201AndAppearsInSchedule()
    {
        var date = new DateOnly(2030, 1, 10);
        var request = Request(date, from: 9, to: 10);

        var response = await _client.PostAsJsonAsync("/api/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<BookingResponse>();
        created.Should().NotBeNull();
        created!.Id.Should().BePositive();
        created.RoomId.Should().Be(RoomId);
        created.Title.Should().Be(request.Title);
        created.Start.Should().Be(request.Start);
        created.End.Should().Be(request.End);
        created.Status.Should().Be("Confirmed");
        response.Headers.Location.Should().NotBeNull();

        var schedule = await GetScheduleAsync(date);
        schedule.Should().ContainSingle(b => b.Id == created.Id);
    }

    [Fact]
    public async Task CreateBooking_OverlappingActiveBooking_Returns409()
    {
        var date = new DateOnly(2030, 1, 11);
        (await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 9, to: 11)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 10, to: 12));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetScheduleAsync(date)).Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateBooking_StartingExactlyWhenAnotherEnds_Returns201()
    {
        var date = new DateOnly(2030, 1, 12);
        (await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 9, to: 10)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 10, to: 11));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var schedule = await GetScheduleAsync(date);
        schedule.Select(b => b.Start.Hour).Should().Equal(9, 10);
    }

    [Fact]
    public async Task CancelBooking_RemovesItFromSchedule_AndSlotCanBeBookedAgain()
    {
        var date = new DateOnly(2030, 1, 13);
        var createResponse = await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 14, to: 15));
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var original = (await createResponse.Content.ReadFromJsonAsync<BookingResponse>())!;

        var cancelResponse = await _client.PostAsync($"/api/bookings/{original.Id}/cancel", content: null);

        cancelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = (await cancelResponse.Content.ReadFromJsonAsync<BookingResponse>())!;
        cancelled.Status.Should().Be("Cancelled");
        cancelled.CancelledAt.Should().NotBeNull();
        (await GetScheduleAsync(date)).Should().BeEmpty();

        var rebookResponse = await _client.PostAsJsonAsync("/api/bookings", Request(date, from: 14, to: 15));

        rebookResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var rebooked = (await rebookResponse.Content.ReadFromJsonAsync<BookingResponse>())!;
        var schedule = await GetScheduleAsync(date);
        schedule.Should().ContainSingle().Which.Id.Should().Be(rebooked.Id);
    }

    [Fact]
    public async Task CreateBooking_SetsCurrentUserAsOwner()
    {
        var date = new DateOnly(2030, 1, 14);

        var booking = await CreateBookingAsync(_client, date, from: 9, to: 10);

        booking.UserId.Should().Be(TestUsers.User1.Id);
    }

    [Fact]
    public async Task CreateBooking_WithoutToken_Returns401()
    {
        var date = new DateOnly(2030, 1, 15);
        var anonymous = factory.CreateClient();

        var response = await anonymous.PostAsJsonAsync("/api/bookings", Request(date, from: 9, to: 10));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetScheduleAsync(date)).Should().BeEmpty();
    }

    [Fact]
    public async Task CancelBooking_ByAnotherUser_Returns403_AndBookingStaysConfirmed()
    {
        var date = new DateOnly(2030, 1, 16);
        var booking = await CreateBookingAsync(_client, date, from: 9, to: 10);

        var response = await _otherUser.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var current = await _client.GetFromJsonAsync<BookingResponse>($"/api/bookings/{booking.Id}");
        current!.Status.Should().Be("Confirmed");
        current.CancelledAt.Should().BeNull();
        (await GetScheduleAsync(date)).Should().ContainSingle(b => b.Id == booking.Id);
    }

    [Fact]
    public async Task CancelBooking_ByAdmin_OfAnotherUsersBooking_Returns200()
    {
        var date = new DateOnly(2030, 1, 17);
        var booking = await CreateBookingAsync(_client, date, from: 9, to: 10);

        var response = await _admin.PostAsync($"/api/bookings/{booking.Id}/cancel", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
        cancelled.Status.Should().Be("Cancelled");
        cancelled.UserId.Should().Be(TestUsers.User1.Id);
        (await GetScheduleAsync(date)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetBooking_ByAnotherUser_Returns403()
    {
        var booking = await CreateBookingAsync(_client, new DateOnly(2030, 1, 18), from: 9, to: 10);

        var response = await _otherUser.GetAsync($"/api/bookings/{booking.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetBooking_ByOwnerAndByAdmin_Returns200()
    {
        var booking = await CreateBookingAsync(_client, new DateOnly(2030, 1, 19), from: 9, to: 10);

        var byOwner = await _client.GetAsync($"/api/bookings/{booking.Id}");
        var byAdmin = await _admin.GetAsync($"/api/bookings/{booking.Id}");

        byOwner.StatusCode.Should().Be(HttpStatusCode.OK);
        byAdmin.StatusCode.Should().Be(HttpStatusCode.OK);
        (await byAdmin.Content.ReadFromJsonAsync<BookingResponse>())!.UserId.Should().Be(TestUsers.User1.Id);
    }

    [Fact]
    public async Task GetBooking_Unknown_Returns404()
    {
        var response = await _client.GetAsync("/api/bookings/999999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<BookingResponse> CreateBookingAsync(HttpClient client, DateOnly date, int from, int to)
    {
        var response = await client.PostAsJsonAsync("/api/bookings", Request(date, from, to));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    private static CreateBookingRequest Request(DateOnly date, int from, int to) => new(
        RoomId,
        $"Meeting {date:yyyy-MM-dd} {from:00}-{to:00}",
        At(date, from),
        At(date, to));

    private static DateTimeOffset At(DateOnly date, int hour) =>
        new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    private async Task<List<ScheduleEntryResponse>> GetScheduleAsync(DateOnly date)
    {
        var response = await _client.GetAsync($"/api/rooms/{RoomId}/bookings?date={date:yyyy-MM-dd}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<ScheduleEntryResponse>>())!;
    }
}
