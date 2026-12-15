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

            var result = await bookings.ExpireOverduePendingAsync(timeProvider.GetUtcNow(), ct);

            if (result.ExpiredBookings > 0)
                logger.LogInformation(
                    "Expired {ExpiredBookings} overdue bookings and cancelled {CancelledPayments} of their open payments.",
                    result.ExpiredBookings, result.CancelledPayments);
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
