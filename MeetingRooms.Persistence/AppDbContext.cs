using MeetingRooms.Domain.Entities;
using MeetingRooms.Persistence.Seed;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder b) =>
        b.HasPostgresExtension("btree_gist")
         .ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly)
         .SeedRooms()
         .SeedUsers();
}
