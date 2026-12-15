using MeetingRooms.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeetingRooms.Persistence.Configurations;

public sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("rooms", t =>
        {
            t.HasCheckConstraint("ck_rooms_capacity_positive", "\"Capacity\" > 0");
            // Room.MinPricePerHourEur: every paid booking then costs more than 0.00.
            t.HasCheckConstraint("ck_rooms_price_minimum", "\"PricePerHourEur\" IS NULL OR \"PricePerHourEur\" >= 1.00");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).UseIdentityByDefaultColumn();

        builder.Property(r => r.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(r => r.Capacity)
            .IsRequired();

        builder.Property(r => r.Location)
            .HasMaxLength(200);

        builder.Property(r => r.IsActive)
            .IsRequired();

        builder.Property(r => r.PricePerHourEur)
            .HasPrecision(10, 2);

        builder.Ignore(r => r.IsPaid);

        builder.HasIndex(r => r.Name).IsUnique();
    }
}
