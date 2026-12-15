using MeetingRooms.Domain.Entities;
using MeetingRooms.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Persistence.Seed;

public static class UserSeed
{
    // Hashes are pre-generated with ASP.NET Core Identity PasswordHasher (PBKDF2), so migrations stay deterministic.
    // Passwords: admin@test.com / Admin123!, userN@test.com / User123!
    public static ModelBuilder SeedUsers(this ModelBuilder modelBuilder)
    {
        var user = modelBuilder.Entity<User>();

        user.Property(u => u.Id).HasIdentityOptions(startValue: 6);

        user.HasData(
            new { Id = 1, Email = "admin@test.com", PasswordHash = "AQAAAAIAAYagAAAAECEuFqOOiDKU9JMJkRNettxeXTrOqwht8uuOoRlEWsnelcb07FOXB2sODskud2KcTA==", Role = UserRole.Admin },
            new { Id = 2, Email = "user1@test.com", PasswordHash = "AQAAAAIAAYagAAAAELg7MRG0eMk1Hzclk36glGDnRJQvIjpDNfT3gf+3sEESwNTFPLDQVWrKlYOwWEjpcQ==", Role = UserRole.User },
            new { Id = 3, Email = "user2@test.com", PasswordHash = "AQAAAAIAAYagAAAAEKBGPOA4siEUlOvgdhZ7TxOVVhnsqqZDmNfvv7gXN5GjZJ1ynapv7Fp3EcsZkiJLOw==", Role = UserRole.User },
            new { Id = 4, Email = "user3@test.com", PasswordHash = "AQAAAAIAAYagAAAAEHWgB7o7/H0bedaaAOoOyU0s6GdP0hyWxlwZWevwjC/kSB/9OP2ikkBDeiV9m1qPEw==", Role = UserRole.User },
            new { Id = 5, Email = "user4@test.com", PasswordHash = "AQAAAAIAAYagAAAAEDQ2edsVQcSFTKTCqq9Ig65io7IWG52A0vwRRJcBqtTMVoNi5LeL/U3TvHxcimxtaQ==", Role = UserRole.User });

        return modelBuilder;
    }
}
