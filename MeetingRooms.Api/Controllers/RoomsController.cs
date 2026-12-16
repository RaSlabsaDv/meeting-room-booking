using FluentValidation;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MeetingRooms.Api.Controllers;

[ApiController]
[Route("api/rooms")]
[Produces("application/json")]
public sealed class RoomsController(
    IRoomService roomService,
    IBookingService bookingService,
    IRoomAvailabilityService availabilityService,
    IValidator<AvailabilityQuery> availabilityValidator) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<RoomResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<RoomResponse>>> GetAll(CancellationToken ct)
    {
        var result = await roomService.GetAllAsync(ct);
        return Ok(result.Select(RoomResponse.FromEntity).ToList());
    }

    [HttpGet("{roomId:int}/bookings")]
    [ProducesResponseType<IReadOnlyList<ScheduleEntryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ScheduleEntryResponse>>> GetSchedule(
        int roomId, [FromQuery, BindRequired] DateOnly date, CancellationToken ct)
    {
        var schedule = await bookingService.GetScheduleAsync(roomId, date, ct);
        return Ok(schedule.Select(ScheduleEntryResponse.FromEntity).ToList());
    }

    [HttpGet("availability")]
    [EndpointSummary("Find rooms and times where a meeting fits")]
    [EndpointDescription(
        "Returns every active room with enough seats, in the given location and within the budget, and every start time " +
        "on the quarter hour at which the meeting fits between existing bookings. 'sort' orders them by time " +
        "(default: start, cost, surplus seats), cost (cost, start, surplus seats) or capacityFit (surplus seats, start, " +
        "cost), each ending with the room id; 'limit' (1-200, default 50) caps the results, 'totalCount' counts them " +
        "all and 'hasMore' tells whether some were left out. Only when nothing matches, 'alternatives' offers up to " +
        "3 slots per reason: LaterTime (the 7 days after 'to'), OverBudget (up to 20% over 'maxBudgetEur') and " +
        "OtherLocation (other locations, when 'location' is given). 'from' and 'to' are ISO 8601 with 'Z' or an offset ('+' encoded as %2B); the range is at most " +
        "30 days, starts no earlier than 2000-01-01 and ends at most 1 year from now, and past times are skipped. " +
        "The location matches ignoring case and surrounding spaces; a blank location means any location. " +
        "Search shows that a slot is taken, also when it is held by a booking still waiting for payment, but never " +
        "by whom. Results are advisory: they are read without locks, so booking a suggested slot can still return " +
        "409 if someone else took it meanwhile.")]
    [ProducesResponseType<AvailabilityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AvailabilityResponse>> SearchAvailability(
        [FromQuery] AvailabilityQuery query, CancellationToken ct)
    {
        await availabilityValidator.ValidateAndThrowAsync(query, ct);

        var search = new AvailabilitySearch(
            IsoInstant.Parse(query.From!),
            IsoInstant.Parse(query.To!),
            TimeSpan.FromMinutes(query.DurationMinutes!.Value),
            query.Participants!.Value,
            query.Location,
            query.MaxBudgetEur,
            AvailabilitySortNames.TryParse(query.Sort, out var sort) ? sort : AvailabilitySort.Time,
            query.Limit ?? AvailabilitySearch.DefaultLimit);

        var result = await availabilityService.SearchAsync(search, ct);
        return Ok(AvailabilityResponse.FromResult(search, result));
    }
}
