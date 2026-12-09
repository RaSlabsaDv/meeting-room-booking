using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.IntegrationTests;

// Each test uses room 1 and its own future UTC date, so tests sharing one database don't affect each other.
public sealed class BookingsApiTests(MeetingRoomsApiFactory factory) : IClassFixture<MeetingRoomsApiFactory>
{
    private const int RoomId = 1;

    private readonly HttpClient _client = factory.CreateClient();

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
        created.Status.Should().Be("Active");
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

    private static CreateBookingRequest Request(DateOnly date, int from, int to) => new(
        RoomId,
        $"Meeting {date:yyyy-MM-dd} {from:00}-{to:00}",
        At(date, from),
        At(date, to));

    private static DateTimeOffset At(DateOnly date, int hour) =>
        new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    private async Task<List<BookingResponse>> GetScheduleAsync(DateOnly date)
    {
        var response = await _client.GetAsync($"/api/rooms/{RoomId}/bookings?date={date:yyyy-MM-dd}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<BookingResponse>>())!;
    }
}
