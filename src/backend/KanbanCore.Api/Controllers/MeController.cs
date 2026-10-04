using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Api.Auth;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("me")]
    [Authorize]
    public class MeController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<GetMyProfileResponse>> Get(
            [FromServices] GetMyProfileHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpPut]
        public async Task<ActionResult> Update(
            [FromServices] UpdateMyProfileHandler handler,
            [FromBody] UpdateMyProfileRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(request, ct);
            return NoContent();
        }

        [HttpPost("change-password")]
        [EnableRateLimiting(AuthRateLimitPolicies.ChangePassword)]
        public async Task<ActionResult> ChangePassword(
            [FromServices] ChangeMyPasswordHandler handler,
            [FromServices] Auth.RefreshTokenCookie refreshTokenCookie,
            [FromBody] ChangeMyPasswordRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(request, ct);
            refreshTokenCookie.Clear();
            return NoContent();
        }
    }
}
