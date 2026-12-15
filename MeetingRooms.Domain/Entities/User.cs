using MeetingRooms.Domain.Enums;
using MeetingRooms.Domain.Exceptions;

namespace MeetingRooms.Domain.Entities;

public sealed class User
{
    public int Id { get; private set; }
    public string Email { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public UserRole Role { get; private set; }

    private User() { }

    private User(string email, string passwordHash, UserRole role)
    {
        Email = email;
        PasswordHash = passwordHash;
        Role = role;
    }

    public static User Create(string email, string passwordHash, UserRole role = UserRole.User)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new DomainValidationException("User email is required.");

        email = NormalizeEmail(email);
        if (!email.Contains('@'))
            throw new DomainValidationException("User email is not valid.");

        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainValidationException("User password hash is required.");

        if (!Enum.IsDefined(role))
            throw new DomainValidationException("User role is not valid.");

        return new User(email, passwordHash, role);
    }

    // Emails are stored lower-cased so lookups and the unique index are case-insensitive.
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
