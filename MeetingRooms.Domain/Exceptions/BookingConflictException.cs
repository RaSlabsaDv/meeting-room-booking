namespace MeetingRooms.Domain.Exceptions;

public sealed class BookingConflictException(int roomId, DateTimeOffset start, DateTimeOffset end)
    : Exception($"Room {roomId} is already booked for part of {start:O} – {end:O}.");
