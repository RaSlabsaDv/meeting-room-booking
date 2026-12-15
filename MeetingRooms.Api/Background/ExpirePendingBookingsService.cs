using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Options;
using Microsoft.Extensions.Options;

namespace MeetingRooms.Api.Background;

// Periodically stores Expired on PendingPayment bookings whose payment window has ended, and Cancelled on their open
// payments. Correctness never depends on it: creation expires overdue bookings under the room lock, so a slot is free
// exactly at PaymentExpiresAt however late this job runs. Safe on several instances at once: each run is one
// idempotent statement that skips rows other transactions hold.
public sealed class ExpirePendingBookingsService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<BookingOptions> options,
    ILogger<ExpirePendingBookingsService> logger) : BackgroundService
{
    // Bookings expired per statement.
    private const int BatchSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ExpirationJobEnabled)
        {
            logger.LogInformation("Booking expiration job is disabled.");
            return;
        }

        var interval = options.Value.ExpirationJobInterval;
        logger.LogInformation("Booking expiration job runs every {Interval}.", interval);

        // Driven by TimeProvider, so tests advance it with a fake clock.
        using var timer = new PeriodicTimer(interval, timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    // Each run gets its own scope, so a failed run leaves nothing behind for the next one.
    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var bookings = scope.ServiceProvider.GetRequiredService<IBookingRepository>();

            // One deadline for the whole run, so bookings that fall due meanwhile wait for the next run.
            var now = timeProvider.GetUtcNow();
            int expired = 0, cancelled = 0;

            // Each batch is its own statement and commits on its own, releasing its row locks before the next one.
            // A full batch means there may be more; a short one means the backlog is done (or the rest is locked).
            ExpirationResult batch;
            do
            {
                batch = await bookings.ExpireOverduePendingAsync(now, BatchSize, ct);
                expired += batch.ExpiredBookings;
                cancelled += batch.CancelledPayments;
            }
            while (batch.ExpiredBookings == BatchSize);

            if (expired > 0)
                logger.LogInformation(
                    "Expired {ExpiredBookings} overdue bookings and cancelled {CancelledPayments} of their open payments.",
                    expired, cancelled);
            else
                logger.LogDebug("No overdue bookings to expire.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The next tick tries again.
            logger.LogError(ex, "Booking expiration run failed.");
        }
    }
}
