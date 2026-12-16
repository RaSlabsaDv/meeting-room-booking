using FluentValidation;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Services;

namespace MeetingRooms.Api.Validators;

public sealed class AvailabilityQueryValidator : AbstractValidator<AvailabilityQuery>
{
    private const int MaxLocationLength = 200;

    private const string InstantMessage =
        "'{PropertyName}' must be an ISO 8601 date and time with 'Z' or an explicit offset, for example 2031-03-10T09:00:00Z.";

    public AvailabilityQueryValidator(TimeProvider timeProvider)
    {
        var step = (int)FreeSlotFinder.Step.TotalMinutes;
        var maxDuration = (int)FreeSlotFinder.MaxDuration.TotalMinutes;
        var maxRange = RoomAvailabilityService.MaxSearchRange;

        RuleFor(x => x.From)
            .Cascade(CascadeMode.Stop)
            .Must(v => IsoInstant.TryParse(v, out _)).WithMessage(InstantMessage)
            .Must(v => IsoInstant.Parse(v!) >= RoomAvailabilityService.EarliestFrom)
            .WithMessage($"'From' must not be before {RoomAvailabilityService.EarliestFrom:yyyy-MM-dd'T'HH:mm:ss'Z'}.");

        // Read per request, from the same clock the search uses.
        RuleFor(x => x.To)
            .Cascade(CascadeMode.Stop)
            .Must(v => IsoInstant.TryParse(v, out _)).WithMessage(InstantMessage)
            .Must(v => IsoInstant.Parse(v!) <= RoomAvailabilityService.LatestTo(timeProvider.GetUtcNow()))
            .WithMessage($"'To' must not be more than {RoomAvailabilityService.MaxYearsAhead} year from now.");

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

        // Counted as searched: surrounding spaces are ignored. A blank location means any location.
        RuleFor(x => x.Location)
            .Must(l => l is null || l.Trim().Length <= MaxLocationLength)
            .WithMessage($"'Location' must not be longer than {MaxLocationLength} characters.");

        RuleFor(x => x.MaxBudgetEur)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MaxBudgetEur is not null);

        RuleFor(x => x.Sort)
            .Must(s => AvailabilitySortNames.TryParse(s, out _))
            .WithMessage($"'Sort' must be one of: {AvailabilitySortNames.All}.");

        RuleFor(x => x.Limit)
            .InclusiveBetween(1, AvailabilitySearch.MaxLimit)
            .When(x => x.Limit is not null);
    }

    // To - From, or null while either one is not a valid instant.
    private static TimeSpan? Range(AvailabilityQuery x) =>
        IsoInstant.TryParse(x.From, out var from) && IsoInstant.TryParse(x.To, out var to) ? to - from : null;
}
