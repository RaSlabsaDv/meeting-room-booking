namespace MeetingRooms.Domain.Enums;

public enum PaymentStatus
{
    Pending,
    Succeeded,
    Failed,
    RefundRequired,

    // Abandoned because its booking was cancelled before the provider reported an outcome.
    // A success reported later still means money was taken, so it moves on to RefundRequired.
    Cancelled
}
