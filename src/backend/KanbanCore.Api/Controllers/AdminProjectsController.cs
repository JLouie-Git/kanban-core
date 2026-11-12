using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;
using KanbanCore.Application.Features.Admin.Projects.GetDetails;
using KanbanCore.Application.Features.Admin.Projects.GetStatistics;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
using KanbanCore.Application.Features.Admin.Projects.GetMembers;
using KanbanCore.Application.Features.Admin.Projects.Reactivate;
using KanbanCore.Application.Features.Admin.Projects.Transfer;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/admin/projects")]
    [Authorize]
    public sealed class AdminProjectsController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<PagedResponse<ProjectDetailsDto>>> GetAll(
            [FromQuery] GetAllProjectsRequest request,
            [FromServices] GetAllProjectsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }

        [HttpGet("statistics")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<ProjectStatisticsDto>> GetStatistics(
            [FromServices] GetProjectStatisticsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpGet("creation-history")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<ProjectCreationHistoryDto>> GetCreationHistory(
            [FromQuery] string? range,
            [FromServices] GetProjectCreationHistoryHandler handler,
            CancellationToken ct)
        {
            // MVC binds blank strings to null. Preserve explicit blanks for validation.
            if (range is null && Request.Query.ContainsKey(nameof(range)))
                range = string.Empty;

            var result = await handler.HandleAsync(range, ct);
            return Ok(result);
        }

        [HttpGet("lookup")]
        public async Task<ActionResult<PagedResponse<ProjectLookupDto>>> Lookup(
            [FromQuery] GetProjectLookupRequest request,
            [FromServices] GetProjectLookupHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }

        [HttpGet("{projectId:guid}")]
        public async Task<ActionResult<ProjectDetailsDto>> GetProjectDetails(
            [FromRoute] Guid projectId,
            [FromServices] GetProjectDetailsAsAdminHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, ct);
            return Ok(result);
        }

        [HttpGet("{projectId:guid}/members")]
        public async Task<ActionResult<PagedResponse<ProjectMemberDto>>> GetProjectMembers(
            [FromRoute] Guid projectId,
            [FromQuery] GetProjectMembersAsAdminRequest request,
            [FromServices] GetProjectMembersAsAdminHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, request, ct);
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

        [HttpPatch("{projectId:guid}/reactivate")]
        public async Task<ActionResult> ReactivateProject(
            [FromRoute] Guid projectId,
            [FromServices] ReactivateProjectAsAdminHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, ct);
            return NoContent();
        }
    }
}
