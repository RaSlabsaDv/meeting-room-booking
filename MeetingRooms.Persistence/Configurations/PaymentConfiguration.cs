using MeetingRooms.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingRooms.Persistence.Configurations;

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public const string PendingPerBookingIndexName = "ux_payments_booking_pending";

    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", t =>
            t.HasCheckConstraint("ck_payments_amount_positive", "\"AmountEur\" > 0"));

        builder.HasKey(p => p.Id);

        // See BookingConfiguration.
        builder.Property<uint>(ConcurrencyToken.PropertyName).IsRowVersion();
        builder.Property(p => p.Id).UseIdentityByDefaultColumn();

        builder.Property(p => p.Provider)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(p => p.ProviderPaymentId)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(p => p.CheckoutUrl)
            .IsRequired()
            .HasMaxLength(2048);

        builder.Property(p => p.AmountEur)
            .IsRequired()
            .HasPrecision(10, 2);

        builder.Property(p => p.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(p => p.ProviderTransactionId)
            .HasMaxLength(200);

        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.CompletedAt);

        builder.HasOne<Booking>()
            .WithMany()
            .HasForeignKey(p => p.BookingId)
            .OnDelete(DeleteBehavior.Restrict);

        // Webhooks look payments up by the provider's id; it is unique only within one provider.
        builder.HasIndex(p => new { p.Provider, p.ProviderPaymentId }).IsUnique();

        // Plain FK index: the filtered one below covers only Pending rows.
        builder.HasIndex(p => p.BookingId);

        // At most one Pending payment per booking, so concurrent StartPayment calls cannot create two.
        builder.HasIndex(p => p.BookingId, PendingPerBookingIndexName)
            .IsUnique()
            .HasFilter("\"Status\" = 'Pending'");
    }
}
