using FluentValidation;
using MeetingRooms.Api.Auth;
using MeetingRooms.Api.Contracts;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRooms.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(
    IUserRepository users,
    IPasswordHasher<User> hasher,
    ITokenService tokenService,
    IValidator<LoginRequest> loginValidator) : ControllerBase
{
    // Checked for unknown emails too, so the response time does not reveal which emails exist.
    private static readonly string DummyPasswordHash =
        new PasswordHasher<User>().HashPassword(null!, "dummy-password");

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        await loginValidator.ValidateAndThrowAsync(request, ct);

        var user = await users.GetByEmailAsync(request.Email, ct);

        var result = hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? DummyPasswordHash, request.Password);
        if (user is null || result == PasswordVerificationResult.Failed)
            return Unauthorized();

        return Ok(tokenService.CreateToken(user));
    }
}
