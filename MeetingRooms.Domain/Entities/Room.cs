using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Entities;

public sealed class Room
{
    public int Id { get; private set; }
    public string Name { get; private set; } = null!;
    public int Capacity { get; private set; }
    public string? Location { get; private set; }
    public bool IsActive { get; private set; }
    public decimal? PricePerHourEur { get; private set; }

    public bool IsPaid => PricePerHourEur is not null;

    private Room() { }

    private Room(string name, int capacity, string? location, decimal? pricePerHourEur)
    {
        Name = name;
        Capacity = capacity;
        Location = location;
        PricePerHourEur = pricePerHourEur;
        IsActive = true;
    }

    public static Room Create(string name, int capacity, string? location = null, decimal? pricePerHourEur = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Room name is required.");

        name = name.Trim();
        if (capacity <= 0)
            throw new DomainValidationException("Room capacity must be greater than zero.");

        location = string.IsNullOrWhiteSpace(location) ? null : location.Trim();

        if (pricePerHourEur <= 0)
            throw new DomainValidationException("Room price per hour must be greater than zero, or null for a free room.");

        return new Room(name, capacity, location, pricePerHourEur);
    }

    public void EnsureAvailableForBooking()
    {
        if (!IsActive)
            throw new RoomUnavailableException(Id);
    }
}
