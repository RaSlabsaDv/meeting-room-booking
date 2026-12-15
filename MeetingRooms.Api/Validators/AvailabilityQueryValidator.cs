using FluentValidation;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Services;

namespace MeetingRooms.Api.Validators;

public sealed class AvailabilityQueryValidator : AbstractValidator<AvailabilityQuery>
{
    private const string InstantMessage =
        "'{PropertyName}' must be an ISO 8601 date and time with 'Z' or an explicit offset, for example 2031-03-10T09:00:00Z.";

    public AvailabilityQueryValidator()
    {
        var step = (int)FreeSlotFinder.Step.TotalMinutes;
        var maxDuration = (int)FreeSlotFinder.MaxDuration.TotalMinutes;
        var maxRange = RoomAvailabilityService.MaxSearchRange;

        RuleFor(x => x.From).Must(v => IsoInstant.TryParse(v, out _)).WithMessage(InstantMessage);
        RuleFor(x => x.To).Must(v => IsoInstant.TryParse(v, out _)).WithMessage(InstantMessage);

        When(x => Range(x) is not null, () =>
        {
            RuleFor(x => x.To)
                .Must((x, _) => Range(x) > TimeSpan.Zero)
                .WithMessage("'To' must be after 'From'.");

            RuleFor(x => x.To)
                .Must((x, _) => Range(x) <= maxRange)
                .WithMessage($"The search range must not exceed {maxRange.TotalDays} days.");
        });

        RuleFor(x => x.DurationMinutes)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .InclusiveBetween(step, maxDuration)
            .Must(m => m!.Value % step == 0).WithMessage($"'Duration Minutes' must be a multiple of {step}.")
            .Must((x, m) => Range(x) is not { } range || range <= TimeSpan.Zero || TimeSpan.FromMinutes(m!.Value) <= range)
            .WithMessage("'Duration Minutes' must not be longer than the search range.");

        RuleFor(x => x.Participants)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.Location).MaximumLength(200);

        RuleFor(x => x.MaxBudgetEur)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MaxBudgetEur is not null);
    }

    // To - From, or null while either one is not a valid instant.
    private static TimeSpan? Range(AvailabilityQuery x) =>
        IsoInstant.TryParse(x.From, out var from) && IsoInstant.TryParse(x.To, out var to) ? to - from : null;
}
