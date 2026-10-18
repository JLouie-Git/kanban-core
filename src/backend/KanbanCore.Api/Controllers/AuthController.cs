using KanbanCore.Api.Auth;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Application.Features.Auth.EmailVerification;
using KanbanCore.Application.Features.Auth.PasswordRecovery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/auth")]
    public class AuthController : ControllerBase
    {
        [HttpPost("forgot-password")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.PasswordRecovery)]
        public async Task<ActionResult> ForgotPassword(
            [FromServices] IPasswordRecoveryService service,
            [FromBody] ForgotPasswordRequest request,
            CancellationToken ct)
        {
            await service.RequestAsync(request.Email, ct);
            return Ok(new { message = "If an eligible account exists, a password reset link has been sent." });
        }

        [HttpPost("reset-password")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.PasswordRecovery)]
        public async Task<ActionResult> ResetPassword(
            [FromServices] IPasswordRecoveryService service,
            [FromBody] ResetPasswordRequest request,
            CancellationToken ct)
        {
            await service.ResetAsync(request.UserId, request.Token, request.NewPassword, ct);
            return NoContent();
        }

        [HttpPost("confirm-email")]
        [Authorize]
        [EnableRateLimiting(AuthRateLimitPolicies.EmailVerification)]
        public async Task<ActionResult> ConfirmEmail(
            [FromServices] ConfirmEmailHandler handler,
            [FromBody] ConfirmEmailRequest request,
            CancellationToken ct)
        {
            var emailConfirmed = await handler.HandleAsync(request, ct);
            if (!emailConfirmed)
                return BadRequest(new { error = "Invalid or expired verification link. Request another verification email." });

            return NoContent();
        }

        [HttpPost("register")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.Register)]
        public async Task<ActionResult<RegistrationStatus>> Register(
            [FromServices] StartRegistrationHandler handler,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RegistrationCookie cookie,
            [FromBody] StartRegistrationRequest request,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);

            var result = await handler.HandleAsync(request, ct);
            cookie.Set(result);
            return Ok(result.Status);
        }

        [HttpPost("register/{registrationId:guid}/verify")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.RegistrationOperations)]
        public async Task<ActionResult> VerifyRegistration(
            Guid registrationId,
            [FromServices] VerifyRegistrationHandler handler,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RegistrationCookie cookie,
            [FromBody] VerifyRegistrationRequest request,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);
            return await handler.HandleAsync(registrationId, cookie.Read(registrationId), request, ct)
                ? NoContent()
                : BadRequest(new { error = "We couldn't verify your code. Check it and try again. If it still fails, select Start again." });
        }

        [HttpPost("register/{registrationId:guid}/resend")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.RegistrationOperations)]
        public async Task<ActionResult<RegistrationStatus>> ResendRegistration(
            Guid registrationId,
            [FromServices] ResendRegistrationHandler handler,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RegistrationCookie cookie,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);
            var result = await handler.HandleAsync(registrationId, cookie.Read(registrationId), ct);
            return result is null
                ? BadRequest(new { error = "We couldn't resend your code. Select Start again to request a new code." })
                : Ok(result);
        }

        [HttpPost("register/{registrationId:guid}/complete")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.RegistrationOperations)]
        public async Task<ActionResult> CompleteRegistration(
            Guid registrationId,
            [FromServices] CompleteRegistrationHandler handler,
            [FromServices] CookieAuthOriginValidator originValidator,
            [FromServices] RegistrationCookie cookie,
            [FromBody] CompleteRegistrationRequest request,
            CancellationToken ct)
        {
            if (!originValidator.IsAllowedForCookieIssue())
                return StatusCode(StatusCodes.Status403Forbidden);
            await handler.HandleAsync(registrationId, cookie.Read(registrationId), request, ct);
            cookie.Clear(registrationId);
            return NoContent();
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.Login)]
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
            var refreshToken = await refreshTokenService.CreateAsync(
                currentUser.GetUserId(token),
                token.SecurityStamp!,
                ct);
            refreshTokenCookie.Set(refreshToken);

            return Ok(token);
        }

        [HttpPost("refresh")]
        [AllowAnonymous]
        [EnableRateLimiting(AuthRateLimitPolicies.Refresh)]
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

            try {
                var refreshToken = refreshTokenCookie.Read();
                if (!string.IsNullOrWhiteSpace(refreshToken))
                    await refreshTokenService.RevokeAsync(refreshToken, ct);
            } catch (UnauthorizedAccessException) {
                // Logout is idempotent: stale refresh cookies should still be cleared.
            } finally {
                refreshTokenCookie.Clear();
            }

            return NoContent();
        }
    }
}
