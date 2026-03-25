using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects/{projectId:guid}/members")]
    [Authorize]
    public class ProjectMembersController : ControllerBase
    {
        [HttpGet("available-users")]
        public async Task<ActionResult> GetAvailableUsers(
            Guid projectId,
            [FromServices] GetAvailableUsersHandler handler,
            [FromQuery] string? search,
            [FromQuery] PaginationRequest pagination,
            CancellationToken ct)
        {
            var request = new GetAvailableUsersRequest(
                projectId, 
                search, 
                pagination.Page, 
                pagination.PageSize
            );

            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }
    }
}
