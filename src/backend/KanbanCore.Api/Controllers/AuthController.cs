using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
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
        private const string RefreshTokenCookieName = "kanban_core_refresh_token";

        [HttpPost("register")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Register(
            [FromServices] RegisterHandler handler,
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromBody] RegisterRequest request,
            CancellationToken ct)
        {
            var token = await handler.HandlerAsync(request);
            var refreshToken = await refreshTokenService.CreateAsync(GetUserId(token), ct);
            SetRefreshTokenCookie(refreshToken);

            return Ok(token);
        }

        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Login(
            [FromServices] LoginHandler handler,
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromBody] LoginRequest request,
            CancellationToken ct)
        {
            var token = await handler.HandleAsync(request);
            var refreshToken = await refreshTokenService.CreateAsync(GetUserId(token), ct);
            SetRefreshTokenCookie(refreshToken);

            return Ok(token);
        }

        [HttpPost("refresh")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Refresh(
            [FromServices] IRefreshTokenService refreshTokenService,
            CancellationToken ct)
        {
            var refreshToken = Request.Cookies[RefreshTokenCookieName];
            var token = await refreshTokenService.RotateAsync(refreshToken ?? string.Empty, ct);
            SetRefreshTokenCookie(token.RefreshToken!);

            return Ok(token);
        }

        [HttpPost("logout")]
        [AllowAnonymous]
        public async Task<ActionResult> Logout(
            [FromServices] IRefreshTokenService refreshTokenService,
            CancellationToken ct)
        {
            var refreshToken = Request.Cookies[RefreshTokenCookieName];

            if (!string.IsNullOrWhiteSpace(refreshToken))
                await refreshTokenService.RevokeAsync(refreshToken, ct);

            ClearRefreshTokenCookie();
            return NoContent();
        }

        private static string GetUserId(AuthResponse token)
        {
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
            var userId = jwt.Claims.FirstOrDefault(x => x.Type == ClaimTypes.NameIdentifier)?.Value
                ?? jwt.Claims.FirstOrDefault(x => x.Type == JwtRegisteredClaimNames.Sub)?.Value;

            if (string.IsNullOrWhiteSpace(userId))
                throw new UnauthorizedAccessException("UserId claim not found.");

            return userId;
        }

        private void SetRefreshTokenCookie(string refreshToken)
        {
            Response.Cookies.Append(RefreshTokenCookieName, refreshToken, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None,
                Expires = DateTimeOffset.UtcNow.AddDays(14)
            });
        }

        private void ClearRefreshTokenCookie()
        {
            Response.Cookies.Delete(RefreshTokenCookieName, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None
            });
        }
    }
}
