using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("auth")]
    public class AuthController : ControllerBase
    {
        private const string RefreshTokenCookieName = "kanban_core_refresh_token";
        private readonly IConfiguration _configuration;

        public AuthController(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        [HttpPost("register")]
        [AllowAnonymous]
        public async Task<ActionResult<AuthResponse>> Register(
            [FromServices] RegisterHandler handler,
            [FromServices] IRefreshTokenService refreshTokenService,
            [FromBody] RegisterRequest request,
            CancellationToken ct)
        {
            if (!IsCookieAuthRequestOriginAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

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
            if (!IsCookieAuthRequestOriginAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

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
            if (!IsCookieAuthRequestOriginAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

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
            if (!IsCookieAuthRequestOriginAllowed())
                return StatusCode(StatusCodes.Status403Forbidden);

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

        private bool IsCookieAuthRequestOriginAllowed()
        {
            var origin = Request.Headers.Origin;
            if (!StringValues.IsNullOrEmpty(origin))
                return IsAllowedOrigin(origin.ToString());

            var referer = Request.Headers.Referer;
            if (!StringValues.IsNullOrEmpty(referer) &&
                Uri.TryCreate(referer.ToString(), UriKind.Absolute, out var refererUri))
                return IsAllowedOrigin(GetOrigin(refererUri));

            return !Request.Cookies.ContainsKey(RefreshTokenCookieName);
        }

        private bool IsAllowedOrigin(string origin)
        {
            var allowedOrigins = _configuration
                .GetSection("Cors:AllowedOrigins")
                .Get<string[]>() ?? [];
            var sameOrigin = $"{Request.Scheme}://{Request.Host}";

            return string.Equals(origin, sameOrigin, StringComparison.OrdinalIgnoreCase) ||
                allowedOrigins.Any(allowed =>
                    string.Equals(
                        allowed.TrimEnd('/'),
                        origin.TrimEnd('/'),
                        StringComparison.OrdinalIgnoreCase));
        }

        private static string GetOrigin(Uri uri)
        {
            return uri.IsDefaultPort
                ? $"{uri.Scheme}://{uri.Host}"
                : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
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
