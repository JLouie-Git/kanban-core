using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetBoardList;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.Deactivate;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Boards.Reactivate;
using KanbanCore.Application.Features.Boards.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects/{projectId:guid}/boards")]
    [Authorize]
    public sealed class BoardsController : ControllerBase
    {
        [HttpGet("{boardId:guid}/activities")]
        public async Task<ActionResult<PagedResponse<ActivityResponse>>> GetActivities(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromQuery] PaginationRequest pagination,
            [FromQuery] ActivityFilterRequest filters,
            [FromServices] GetBoardActivitiesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, boardId, pagination, ct, filters);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<CreateBoardResponse>> Create(
            [FromRoute] Guid projectId,
            [FromServices] CreateBoardHandler handler,
            [FromBody] CreateBoardRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, request, ct);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<PagedResponse<GetBoardListItemResponse>>> GetList(
            [FromRoute] Guid projectId,
            [FromQuery] PaginationRequest pagination,
            [FromServices] GetBoardsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, pagination, ct);
            return Ok(result);
        }

        [HttpGet("project-list")]
        public async Task<ActionResult<PagedResponse<GetProjectBoardListItemResponse>>> GetProjectList(
            [FromRoute] Guid projectId,
            [FromQuery] PaginationRequest pagination,
            [FromServices] GetProjectBoardsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, pagination, ct);
            return Ok(result);
        }

        [HttpGet("{boardId:guid}")]
        public async Task<ActionResult<GetBoardDetailsResponse>> GetDetails(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromServices] GetBoardDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, boardId, ct);
            return Ok(result);
        }

        [HttpGet("{boardId:guid}/drawer")]
        public async Task<ActionResult<GetBoardDrawerDetailsResponse>> GetDrawerDetails(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromServices] GetBoardDrawerDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, boardId, ct);
            return Ok(result);
        }

        [HttpGet("{boardId:guid}/workspace-summary")]
        public async Task<ActionResult<GetBoardWorkspaceSummaryResponse>> GetWorkspaceSummary(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromServices] GetBoardWorkspaceSummaryHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, boardId, ct);
            return Ok(result);
        }

        [HttpPatch("{boardId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromServices] UpdateBoardHandler handler,
            [FromBody] UpdateBoardRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(projectId, boardId, request, ct);
            return NoContent();
        }

        [HttpDelete("{boardId:guid}")]
        public async Task<ActionResult> Deactivate(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromQuery] uint? version,
            [FromServices] DeactivateBoardHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(projectId, boardId, version.Value, ct);
            return NoContent();
        }

        [HttpPatch("{boardId:guid}/reactivate")]
        public async Task<ActionResult> Reactivate(
            [FromRoute] Guid projectId,
            [FromRoute] Guid boardId,
            [FromQuery] uint? version,
            [FromServices] ReactivateBoardHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(projectId, boardId, version.Value, ct);
            return NoContent();
        }
    }
}
