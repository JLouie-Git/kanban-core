using KanbanCore.Application.Features.Me.GetMyProfile;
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
            [FromServices] GetMyProfileHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }
        
    }
}
