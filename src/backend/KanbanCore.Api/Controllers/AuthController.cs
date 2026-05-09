using KanbanCore.Api.Auth;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("auth")]
    public class AuthController : ControllerBase
    {
        [HttpPost("register")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Register(
            [FromServices] RegisterHandler handler,
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] CurrentUser currentUser,
            [FromServices] RefreshTokenCookie refreshTokenCookie,
            [FromBody] RegisterRequest request,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);

            var token = await handler.HandlerAsync(request);
            var refreshToken = await refreshTokenService.CreateAsync(currentUser.GetUserId(token), ct);
            refreshTokenCookie.Set(refreshToken);

            return Ok(token);
        }

        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Login(
            [FromServices] LoginHandler handler,
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] CurrentUser currentUser,
            [FromServices] RefreshTokenCookie refreshTokenCookie,
            [FromBody] LoginRequest request,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);

            var token = await handler.HandleAsync(request);
            var refreshToken = await refreshTokenService.CreateAsync(currentUser.GetUserId(token), ct);
            refreshTokenCookie.Set(refreshToken);

            return Ok(token);
        }

        [HttpPost("refresh")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Refresh(
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RefreshTokenCookie refreshTokenCookie,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

            var token = await refreshTokenService.RotateAsync(refreshTokenCookie.Read() ?? string.Empty, ct);
            refreshTokenCookie.Set(token.RefreshToken!);

            return Ok(token);
        }

        [HttpPost("logout")]
        [AllowAnonymous]
        public async Task<ActionResult> Logout(
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RefreshTokenCookie refreshTokenCookie,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

            try
            {
                var refreshToken = refreshTokenCookie.Read();
                if (!string.IsNullOrWhiteSpace(refreshToken))
                    await refreshTokenService.RevokeAsync(refreshToken, ct);
            }
            catch (UnauthorizedAccessException)
            {
                // Logout is idempotent: stale refresh cookies should still be cleared.
            }
            finally
            {
                refreshTokenCookie.Clear();
            }

            return NoContent();
        }
    }
}
