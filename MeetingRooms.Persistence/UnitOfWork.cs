using System.Data;
using MeetingRooms.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence;

public sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    // How long a statement in the transaction may wait for a row lock before failing with 55P03.
    private const string SetLockTimeoutSql = "SET LOCAL lock_timeout = '5s'";

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default)
    {
        // Translated outside the execution strategy, so a retrying strategy still gets to retry transient errors first.
        try
        {
            if (db.Database.CurrentTransaction is not null)
            {
                // Already inside a transaction: join it rather than nest.
                await work(ct);
                return;
            }

            var strategy = db.Database.CreateExecutionStrategy();
            var attempt = 0;

            await strategy.ExecuteAsync(async () =>
            {
                // A retry starts clean: entities added by the failed attempt must not be saved again.
                if (attempt++ > 0)
                    db.ChangeTracker.Clear();

                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                await db.Database.ExecuteSqlRawAsync(SetLockTimeoutSql, ct);

                await work(ct);

                await transaction.CommitAsync(ct);
            });
        }
        catch (Exception ex) when (PostgresErrorTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }
    }
}
