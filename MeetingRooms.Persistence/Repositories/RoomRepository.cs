using MeetingRooms.Domain.Abstractions;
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
}
