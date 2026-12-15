namespace MeetingRooms.Persistence.Repositories;

internal static class RowLocks
{
    // Outside a transaction a row lock would be released as soon as its statement ends.
    public static void EnsureInTransaction(AppDbContext db)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Row locks can only be taken inside a transaction.");
    }
}
