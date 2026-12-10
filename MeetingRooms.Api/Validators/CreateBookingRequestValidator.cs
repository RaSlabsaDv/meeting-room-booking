using FluentValidation;
using MeetingRooms.Api.Contracts;

namespace MeetingRooms.Api.Validators;

public sealed class CreateBookingRequestValidator : AbstractValidator<CreateBookingRequest>
{
    public CreateBookingRequestValidator()
    {
        RuleFor(x => x.RoomId)
            .GreaterThan(0);

        RuleFor(x => x.Title)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.Start)
            .NotEmpty();

        RuleFor(x => x.End)
            .NotEmpty()
            .GreaterThan(x => x.Start)
            .WithMessage("'End' must be strictly after 'Start'.");

        RuleFor(x => x.Amount)
            .GreaterThan(0)
            .When(x => x.Amount is not null);

        RuleFor(x => x.Currency)
            .Matches("^[A-Za-z]{3}$")
            .WithMessage("'Currency' must be a 3-letter code.")
            .When(x => x.Currency is not null);

        RuleFor(x => x)
            .Must(x => (x.Amount is null) == (x.Currency is null))
            .WithName("Amount")
            .WithMessage("'Amount' and 'Currency' must be provided together.");
    }
}
