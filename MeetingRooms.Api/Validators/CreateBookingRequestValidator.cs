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
    }
}
