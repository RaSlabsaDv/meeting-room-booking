using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Domain.Abstractions;

// Serializes every change to one room's schedule: creation, cancellation, payment and expiry of its bookings.
// Rooms are locked independently, so bookings for different rooms never wait for each other.
// Lock order everywhere: room, then booking, then payment.
public interface IRoomLock
{
    // Locks the room until the current transaction ends and returns its current state, or null if it does not exist.
    // Must be called inside IUnitOfWork.ExecuteInTransactionAsync.
    Task<Room?> AcquireAsync(int roomId, CancellationToken ct = default);
}
