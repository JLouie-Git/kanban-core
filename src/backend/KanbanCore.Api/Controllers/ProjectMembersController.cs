using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.ProjectMembers.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Remove;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects/{projectId:guid}/members")]
    [Authorize]
    public class ProjectMembersController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<PagedResponse<ProjectMemberDto>>> GetMembers(
            [FromRoute] Guid projectId,
            [FromServices] GetProjectMembersHandler handler,
            [FromQuery] PaginationRequest pagination,
            [FromQuery] string? search,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, pagination, search, ct);
            return Ok(result);
        }

        [HttpGet("available-users")]
        public async Task<ActionResult<PagedResponse<AvailableUserDto>>> GetAvailableUsers(
            [FromRoute] Guid projectId,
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

        [HttpPost]
        public async Task<ActionResult> AddMember(
            [FromRoute] Guid projectId,
            [FromBody] AddProjectMemberRequest request,
            [FromServices] AddProjectMemberHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, request.NewMemberId, ct);
            return NoContent();
        }

        [HttpPost("bulk")]
        public async Task<ActionResult<AddProjectMembersResponse>> AddMembersBulk(
            [FromRoute] Guid projectId,
            [FromServices] AddProjectMembersHandler handler,
            [FromBody] AddProjectMembersRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, request, ct);
            return Ok(result);
        }

        [HttpDelete("{userId}")]
        public async Task<ActionResult> RemoveMember(
            [FromRoute] Guid projectId,
            [FromRoute] string userId,
            [FromServices] RemoveProjectMemberHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, userId, ct);
            return NoContent();
        }

        [HttpPatch("{userId}/reactivate")]
        public async Task<ActionResult> ReactivateMember(
            [FromRoute] Guid projectId,
            [FromRoute] string userId,
            [FromServices] ReactivateProjectMemberHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, userId, ct);
            return NoContent();
        }
    }
}
