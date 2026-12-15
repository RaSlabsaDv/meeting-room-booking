using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Entities;

namespace MeetingRooms.Api.Auth;

public interface ITokenService
{
    LoginResponse CreateToken(User user);
}
