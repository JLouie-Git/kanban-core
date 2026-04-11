using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetMembers;
using KanbanCore.Application.Features.Admin.Projects.Reactivate;
using KanbanCore.Application.Features.Admin.Projects.Transfer;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("admin/projects")]
    [Authorize]
    public class AdminProjectsController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<PagedResponse<ProjectDetailsDto>>> GetAll(
            [FromQuery] PaginationRequest paginationRequest,
            [FromServices] GetAllProjectsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(paginationRequest, ct);
            return Ok(result);
        }

        [HttpGet("{projectId:guid}/members")]
        public async Task<ActionResult<PagedResponse<ProjectMemberDto>>> GetProjectMembers(
            [FromRoute] Guid projectId,
            [FromQuery] PaginationRequest paginationRequest,
            [FromServices] GetProjectMembersAsAdminHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, paginationRequest, ct);
            return Ok(result);
        }

        [HttpPatch("{projectId:guid}/{userId}/ownership")]
        public async Task<ActionResult> TransferOwnership(
            [FromRoute] Guid projectId,
            [FromRoute] string userId,
            [FromServices] TransferProjectOwnershipHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, userId, ct);
            return NoContent();
        }

        [HttpPatch("{projectId:guid}/{userId}/reactivate")]
        public async Task<ActionResult> ReactivateProject(
            [FromRoute] Guid projectId,
            [FromRoute] string userId,
            [FromServices] ReactivateProjectAsAdminHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, userId, ct);
            return NoContent();
        }
    }
}
