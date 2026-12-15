using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Availability;
using MeetingRooms.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Repositories;

public sealed class RoomRepository(AppDbContext db) : IRoomRepository
{
    public async Task<IReadOnlyList<Room>> GetAllAsync(CancellationToken ct = default) =>
        await db.Rooms
            .AsNoTracking()
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

    public Task<Room?> GetByIdAsync(int roomId, CancellationToken ct = default) =>
        db.Rooms
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == roomId, ct);

    public Task<bool> ExistsAsync(int roomId, CancellationToken ct = default) =>
        db.Rooms.AnyAsync(r => r.Id == roomId, ct);

    public async Task<IReadOnlyList<RoomCandidate>> GetSearchCandidatesAsync(int minCapacity, CancellationToken ct = default) =>
        await db.Rooms
            .AsNoTracking()
            .Where(r => r.IsActive && r.Capacity >= minCapacity)
            .OrderBy(r => r.Id)
            .Select(r => new RoomCandidate(r.Id, r.Name, r.Capacity, r.Location, r.PricePerHourEur))
            .ToListAsync(ct);
}
