using MeetingRooms.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRooms.Api.Infrastructure;

public sealed class DomainExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<DomainExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            FluentValidation.ValidationException ex => CreateValidationProblem(ex),
            DomainValidationException => Problem(StatusCodes.Status400BadRequest, "Validation failed", exception.Message),
            InvalidPaymentSignatureException => Problem(StatusCodes.Status400BadRequest, "Invalid payment signature", exception.Message),
            UnsupportedCurrencyException => Problem(StatusCodes.Status400BadRequest, "Unsupported currency", exception.Message),
            ForbiddenException => Problem(StatusCodes.Status403Forbidden, "Forbidden", exception.Message),
            NotFoundException => Problem(StatusCodes.Status404NotFound, "Resource not found", exception.Message),
            BookingConflictException => Problem(StatusCodes.Status409Conflict, "Booking conflict", exception.Message),
            PaymentWindowExpiredException => Problem(StatusCodes.Status409Conflict, "Payment window expired", exception.Message),
            InvalidPaymentStateException => Problem(StatusCodes.Status409Conflict, "Invalid payment state", exception.Message),
            InvalidBookingStateException => Problem(StatusCodes.Status409Conflict, "Invalid booking state", exception.Message),
            RoomUnavailableException => Problem(StatusCodes.Status409Conflict, "Room unavailable", exception.Message),
            ExchangeRateUnavailableException => Problem(StatusCodes.Status503ServiceUnavailable, "Exchange rate unavailable", exception.Message),
            ServiceBusyException => Problem(StatusCodes.Status503ServiceUnavailable, "Service busy", exception.Message),
            _ => null
        };

        // Not a known exception: let the default handler return a generic 500 ProblemDetails.
        if (problem is null)
            return false;

        logger.LogInformation("Handled {ExceptionType}: {Message}", exception.GetType().Name, exception.Message);

        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }

    private static ProblemDetails Problem(int status, string title, string detail) => new()
    {
        Status = status,
        Title = title,
        Detail = detail
    };

    private static ValidationProblemDetails CreateValidationProblem(FluentValidation.ValidationException exception)
    {
        var errors = exception.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

        return new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Validation failed"
        };
    }
}
