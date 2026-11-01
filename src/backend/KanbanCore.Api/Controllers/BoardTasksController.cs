using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetTaskList;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/boards/{boardId:guid}/tasks")]
    [Authorize]
    public sealed class BoardTasksController : ControllerBase
    {
        [HttpGet("{taskId:guid}/activities")]
        public async Task<ActionResult<PagedResponse<ActivityResponse>>> GetActivities(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromQuery] PaginationRequest pagination,
            [FromQuery] ActivityFilterRequest filters,
            [FromServices] GetTaskActivitiesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, pagination, ct, filters);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<CreateTaskResponse>> Create(
            [FromRoute] Guid boardId,
            [FromServices] CreateTaskHandler handler,
            [FromBody] CreateTaskRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, request, ct);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<GetTaskListItemResponse>>> GetList(
            [FromRoute] Guid boardId,
            [FromQuery] Guid columnId,
            [FromServices] GetTasksHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, columnId, ct);
            return Ok(result);
        }

        [HttpGet("{taskId:guid}")]
        public async Task<ActionResult<GetTaskDetailsResponse>> GetDetails(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromServices] GetTaskDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, ct);
            return Ok(result);
        }

        [HttpPut("{taskId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromServices] UpdateTaskHandler handler,
            [FromBody] UpdateTaskRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, taskId, request, ct);
            return NoContent();
        }

        [HttpDelete("{taskId:guid}")]
        public async Task<ActionResult> Delete(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromQuery] uint? version,
            [FromServices] DeleteTaskHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(boardId, taskId, version.Value, ct);
            return NoContent();
        }

        [HttpPatch("{taskId:guid}/position")]
        public async Task<ActionResult> UpdatePosition(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromServices] UpdateTaskPositionHandler handler,
            [FromBody] UpdateTaskPositionRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, taskId, request, ct);
            return NoContent();
        }

        [HttpPatch("{taskId:guid}/active-state")]
        public async Task<ActionResult> UpdateActiveState(
            [FromRoute] Guid boardId,
            [FromRoute] Guid taskId,
            [FromServices] UpdateTaskActiveStateHandler handler,
            [FromBody] UpdateTaskActiveStateRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, taskId, request, ct);
            return NoContent();
        }
    }
}
