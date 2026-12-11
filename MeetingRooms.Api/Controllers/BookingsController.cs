using FluentValidation;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRooms.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/bookings")]
[Produces("application/json")]
public sealed class BookingsController(
    IBookingService bookingService,
    IPaymentService paymentService,
    IValidator<CreateBookingRequest> createValidator) : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<BookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BookingResponse>> GetById(int id, CancellationToken ct)
    {
        var booking = await bookingService.GetByIdAsync(id, ct);
        return Ok(BookingResponse.FromEntity(booking));
    }

    [HttpPost]
    [ProducesResponseType<BookingResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<BookingResponse>> Create(CreateBookingRequest request, CancellationToken ct)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var booking = await bookingService.CreateAsync(
            request.RoomId, request.Title, request.Start, request.End, request.Amount, request.Currency, ct);

        return CreatedAtAction(nameof(GetById), new { id = booking.Id }, BookingResponse.FromEntity(booking));
    }

    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType<BookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BookingResponse>> Cancel(int id, CancellationToken ct)
    {
        var booking = await bookingService.CancelAsync(id, ct);
        return Ok(BookingResponse.FromEntity(booking));
    }

    [HttpPost("{id:int}/payments")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PaymentResponse>> StartPayment(int id, CancellationToken ct)
    {
        var payment = await paymentService.StartPaymentAsync(id, ct);
        return StatusCode(StatusCodes.Status201Created, PaymentResponse.FromEntity(payment));
    }
}
