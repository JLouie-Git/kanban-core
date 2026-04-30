using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/columns/{columnId:guid}/tasks")]
    [Authorize]
    public sealed class ColumnTasksController : ControllerBase
    {
        [HttpPost]
        public async Task<ActionResult<CreateTaskResponse>> Create(
            [FromRoute] Guid columnId,
            [FromServices] CreateTaskHandler handler,
            [FromBody] CreateTaskRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(columnId, request, ct);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<GetTaskListItemResponse>>> GetList(
            [FromRoute] Guid columnId,
            [FromServices] GetTasksHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(columnId, ct);
            return Ok(result);
        }

        [HttpGet("{taskId:guid}")]
        public async Task<ActionResult<GetTaskDetailsResponse>> GetDetails(
            [FromRoute] Guid columnId,
            [FromRoute] Guid taskId,
            [FromServices] GetTaskDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(columnId, taskId, ct);
            return Ok(result);
        }

        [HttpPut("{taskId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid columnId,
            [FromRoute] Guid taskId,
            [FromServices] UpdateTaskHandler handler,
            [FromBody] UpdateTaskRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(columnId, taskId, request, ct);
            return NoContent();
        }

        [HttpPatch("{taskId:guid}/position")]
        public async Task<ActionResult> UpdatePosition(
            [FromRoute] Guid columnId,
            [FromRoute] Guid taskId,
            [FromServices] UpdateTaskPositionHandler handler,
            [FromBody] UpdateTaskPositionRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(columnId, taskId, request, ct);
            return NoContent();
        }
    }
}
