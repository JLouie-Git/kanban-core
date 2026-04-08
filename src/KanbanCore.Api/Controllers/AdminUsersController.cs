using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.AdminUsers.GetAll;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("admin")]
    [Authorize]
    public class AdminUsersController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<PagedResponse<UserDetailsDto>>> GetAll(
            [FromQuery] PaginationRequest paginationRequest,
            [FromServices] GetAllUsersHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(paginationRequest, ct);
            return Ok(result);
        }

        [HttpDelete("{userId}")]
        public async Task<ActionResult> Deactivate(
            string userId,
            CancellationToken ct)
        {
            return NoContent();
        }
    }
}
