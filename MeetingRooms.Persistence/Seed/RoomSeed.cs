using MeetingRooms.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Seed;

public static class RoomSeed
{
    public static ModelBuilder SeedRooms(this ModelBuilder modelBuilder)
    {
        var room = modelBuilder.Entity<Room>();

        room.Property(r => r.Id).HasIdentityOptions(startValue: 5);

        // Room1 and Room4 are free, Room2 and Room3 are paid.
        room.HasData(
            new { Id = 1, Name = "Room1", Capacity = 10, Location = "Floor 1", IsActive = true, PricePerHourEur = (decimal?)null },
            new { Id = 2, Name = "Room2", Capacity = 15, Location = "Floor 1", IsActive = true, PricePerHourEur = (decimal?)20.00m },
            new { Id = 3, Name = "Room3", Capacity = 30, Location = "Floor 2", IsActive = true, PricePerHourEur = (decimal?)35.50m },
            new { Id = 4, Name = "Room4", Capacity = 50, Location = "Floor 3", IsActive = false, PricePerHourEur = (decimal?)null });

        return modelBuilder;
    }
}
