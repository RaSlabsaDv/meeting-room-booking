namespace MeetingRooms.Domain.Abstractions;

public interface ICurrentUser
{
    int UserId { get; }

    bool IsAdmin { get; }
}
