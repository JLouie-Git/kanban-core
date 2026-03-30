using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("me")]
    [Authorize]
    public class MeController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<GetMyProfileResponse>> Get(
            [FromServices] GetMyProfileHandler handler)
        {
            var result = await handler.HandleAsync();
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
        public async Task<ActionResult> ChangePassword(
            [FromServices] ChangeMyPasswordHandler handler,
            [FromBody] ChangeMyPasswordRequest request)
        {
            await handler.HandleAsync(request);
            return NoContent();
        }
    }
}
