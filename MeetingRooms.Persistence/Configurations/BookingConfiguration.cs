using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingRooms.Persistence.Configurations;

public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    // Created by raw SQL in migration AddBookingNoOverlapConstraint (EF Core cannot model exclusion constraints):
    // EXCLUDE USING gist ("RoomId" WITH =, tstzrange("Start", "End", '[)') WITH &&)
    //   WHERE ("Status" IN ('Confirmed', 'PendingPayment'))
    // Renaming either status value requires a migration that recreates the constraint.
    public const string NoOverlapConstraintName = "ex_bookings_room_no_overlap";

    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("bookings", t =>
            t.HasCheckConstraint("ck_bookings_end_after_start", "\"End\" > \"Start\""));

        builder.HasKey(b => b.Id);

        // Optimistic concurrency on PostgreSQL's xmin system column: an UPDATE of a row someone else changed since it
        // was read fails with DbUpdateConcurrencyException. A safeguard under the room and row locks.
        builder.Property<uint>(ConcurrencyToken.PropertyName).IsRowVersion();
        builder.Property(b => b.Id).UseIdentityByDefaultColumn();

        builder.Property(b => b.Title)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(b => b.Start).IsRequired();
        builder.Property(b => b.End).IsRequired();
        builder.Property(b => b.CancelledAt);
        builder.Property(b => b.PaymentExpiresAt);

        builder.Property(b => b.PriceEur)
            .HasPrecision(10, 2);

        builder.Property(b => b.OriginalAmount).HasPrecision(18, 2);
        builder.Property(b => b.OriginalCurrency).HasMaxLength(3);
        builder.Property(b => b.AmountEur).HasPrecision(18, 2);
        builder.Property(b => b.ExchangeRate).HasPrecision(18, CurrencyConverter.RateDecimals);
        builder.Property(b => b.ExchangeRateDate);
        builder.Property(b => b.ExchangeRateSource).HasMaxLength(50);

        builder.Property(b => b.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.HasOne<Room>()
            .WithMany()
            .HasForeignKey(b => b.RoomId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Covers overlap checks and the daily schedule: WHERE RoomId = @id AND Status IN ('Confirmed', 'PendingPayment') AND Start < @to AND End > @from
        builder.HasIndex(b => new { b.RoomId, b.Status, b.Start, b.End });
    }
}
