namespace MeetingRooms.Domain.Availability;

// The room fields a search needs; read without tracking.
public sealed record RoomCandidate(int Id, string Name, int Capacity, string? Location, decimal? PricePerHourEur)
{
    public bool IsPaid => PricePerHourEur is not null;
}
