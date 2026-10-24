using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Delete;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.Application.Features.TaskComments.GetRevisions;
using KanbanCore.Application.Features.TaskComments.Get;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/boards/{boardId:guid}/tasks/{taskId:guid}/comments")]
    public sealed class TaskCommentsController : ControllerBase
    {
        [HttpGet("{commentId:guid}")]
        public async Task<ActionResult<TaskCommentSnapshotResponse>> Get(
            Guid boardId, Guid taskId, Guid commentId,
            [FromServices] GetTaskCommentHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, commentId, ct);
            return Ok(result);
        }

        [HttpGet("{commentId:guid}/revisions")]
        public async Task<ActionResult<IReadOnlyList<TaskCommentRevisionResponse>>> GetRevisions(
            Guid boardId, Guid taskId, Guid commentId,
            [FromServices] GetTaskCommentRevisionsHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, commentId, ct);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<TaskCommentPageResponse>> GetList(
            Guid boardId, Guid taskId, [FromQuery] string? cursor,
            [FromQuery] int? pageSize, [FromServices] GetTaskCommentsHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, null, pageSize, cursor, ct);
            return Ok(result);
        }

        [HttpGet("{commentId:guid}/replies")]
        public async Task<ActionResult<TaskCommentPageResponse>> GetReplies(
            Guid boardId, Guid taskId, Guid commentId, [FromQuery] string? cursor,
            [FromQuery] int? pageSize, [FromServices] GetTaskCommentsHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, commentId, pageSize, cursor, ct);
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
        public async Task<ActionResult<TaskCommentContentResponse>> Update(
            Guid boardId, Guid taskId, Guid commentId, [FromBody] UpdateTaskCommentRequest request,
            [FromServices] UpdateTaskCommentHandler handler, CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, taskId, commentId, request, ct);
            return Ok(result);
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
