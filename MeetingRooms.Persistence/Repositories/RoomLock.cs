using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Repositories;

public sealed class RoomLock(AppDbContext db) : IRoomLock
{
    public async Task<Room?> AcquireAsync(int roomId, CancellationToken ct = default)
    {
        // Outside a transaction the row lock would be released as soon as the statement ends.
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A room lock can only be taken inside a transaction.");

        // FOR NO KEY UPDATE conflicts with itself, so callers locking the same room queue up, but not with the
        // KEY SHARE lock that inserting a booking takes on its room for the foreign key check.
        // ToListAsync keeps EF from wrapping the locking query in a subquery.
        var locked = await db.Rooms
            .FromSql($"""SELECT * FROM rooms WHERE "Id" = {roomId} FOR NO KEY UPDATE""")
            .AsNoTracking()
            .ToListAsync(ct);

        return locked.SingleOrDefault();
    }
}
