using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Delete;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Application.Features.TaskComments.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/boards/{boardId:guid}/tasks/{taskId:guid}/comments")]
    public sealed class TaskCommentsController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<TaskCommentResponse>>> GetList(
            Guid boardId, Guid taskId, [FromServices] GetTaskCommentsHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, ct);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<TaskCommentResponse>> Create(
            Guid boardId, Guid taskId, [FromBody] CreateTaskCommentRequest request,
            [FromServices] CreateTaskCommentHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, request, ct);
            return Ok(result);
        }

        [HttpPut("{commentId:guid}")]
        public async Task<ActionResult> Update(
            Guid boardId, Guid taskId, Guid commentId, [FromBody] UpdateTaskCommentRequest request,
            [FromServices] UpdateTaskCommentHandler handler, CancellationToken ct)
        {
            await handler.HandleAsync(boardId, taskId, commentId, request, ct);
            return NoContent();
        }

        [HttpDelete("{commentId:guid}")]
        public async Task<ActionResult> Delete(
            Guid boardId, Guid taskId, Guid commentId, [FromQuery] uint? version,
            [FromServices] DeleteTaskCommentHandler handler, CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(boardId, taskId, commentId, version.Value, ct);
            return NoContent();
        }
    }
}
