using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Features.Projects.Deactivate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Features.Activities.GetProjectList;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects")]
    [Authorize]
    public sealed class ProjectsController : ControllerBase
    {
        [HttpGet("{projectId:guid}/activities")]
        public async Task<ActionResult<ActivityPageResponse>> GetActivities(
            [FromRoute] Guid projectId,
            [FromQuery] ActivityPageRequest pagination,
            [FromQuery] ActivityFilterRequest filters,
            [FromServices] GetProjectActivitiesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, pagination, ct, filters);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<CreateProjectResponse>> Create(
            [FromServices] CreateProjectHandler handler,
            [FromBody] CreateProjectRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<PagedResponse<GetMyProjectResponse>>> GetMine(
            [FromServices] GetMyProjectHandler handler,
            [FromQuery] PaginationRequest pagination,
            CancellationToken ct,
            [FromQuery] bool ownedByMe = false,
            [FromQuery] bool? isActive = null,
            [FromQuery] string? search = null)
        {
            var result = await handler.HandleAsync(pagination, ownedByMe, isActive, search, ct);
            return Ok(result);
        }

        [HttpGet("{projectId:guid}")]
        public async Task<ActionResult<GetProjectDetailsResponse>> GetDetails(
            [FromRoute] Guid projectId,
            [FromServices] GetProjectDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, ct);
            return Ok(result);
        }

        [HttpPut("{projectId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid projectId,
            [FromServices] UpdateProjectHandler handler,
            [FromBody] UpdateProjectRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, request, ct);
            return NoContent();
        }

        [HttpDelete("{projectId:guid}")]
        public async Task<ActionResult> Deactivate(
            [FromRoute] Guid projectId,
            [FromQuery] uint? version,
            [FromServices] DeactivateProjectHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(projectId, version.Value, ct);
            return NoContent();
        }

        [HttpPost("{projectId:guid}/reactivate")]
        public async Task<ActionResult> Reactivate(
            [FromRoute] Guid projectId,
            [FromQuery] uint? version,
            [FromServices] ReactivateProjectHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(projectId, version.Value, ct);
            return NoContent();
        }

        [HttpPost("{projectId:guid}/transfer-owner")]
        public async Task<ActionResult> TransferOwner(
            [FromRoute] Guid projectId,
            [FromBody] TransferProjectOwnerRequest request,
            [FromServices] TransferProjectOwnerHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, request, ct);
            return NoContent();
        }

        [HttpGet("{projectId:guid}/transfer-owner/candidates")]
        public async Task<ActionResult<PagedResponse<AvailableUserDto>>> GetTransferOwnerCandidates(
            [FromRoute] Guid projectId,
            [FromServices] GetProjectOwnerTransferCandidatesHandler handler,
            [FromQuery] GetProjectOwnerTransferCandidatesRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, request, ct);
            return Ok(result);
        }
    }
}
