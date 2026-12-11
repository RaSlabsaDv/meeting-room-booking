using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MeetingRooms.Api.Controllers;

[ApiController]
[Route("api/rooms")]
[Produces("application/json")]
public sealed class RoomsController(IRoomService roomService, IBookingService bookingService) : ControllerBase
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
}
