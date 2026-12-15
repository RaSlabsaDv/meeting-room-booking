namespace MeetingRooms.Domain.Abstractions;

public interface IUnitOfWork
{
    // Runs work in one Read Committed transaction and commits it if work completes; any exception rolls it back.
    // Lock waits are bounded: a lock that cannot be acquired in time surfaces as ServiceBusyException.
    // Work may be run more than once if the persistence layer retries transient failures, so it must not
    // make external calls or depend on state it changed in an earlier attempt.
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default);
}
