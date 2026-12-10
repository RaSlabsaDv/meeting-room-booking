using System.Security.Claims;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Enums;

namespace MeetingRooms.Api.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public int UserId =>
        int.TryParse(Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            ? userId
            : throw new InvalidOperationException("Current user is not authenticated.");

    public bool IsAdmin => Principal.IsInRole(nameof(UserRole.Admin));

    private ClaimsPrincipal Principal =>
        httpContextAccessor.HttpContext?.User
            ?? throw new InvalidOperationException("Current user is not available outside of an HTTP request.");
}
