using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Statuses.Reorder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/boards/{boardId:guid}/statuses")]
    [Authorize]
    public sealed class StatusesController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<GetStatusListItemResponse>>> GetList(
            [FromRoute] Guid boardId,
            [FromServices] GetStatusesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, ct);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<CreateStatusResponse>> Create(
            [FromRoute] Guid boardId,
            [FromServices] CreateStatusHandler handler,
            [FromBody] CreateStatusRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, request, ct);
            return Ok(result);
        }

        [HttpPut("{statusId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid boardId,
            [FromRoute] Guid statusId,
            [FromServices] UpdateStatusHandler handler,
            [FromBody] UpdateStatusRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, statusId, request, ct);
            return NoContent();
        }

        [HttpPatch("{statusId:guid}/order")]
        public async Task<ActionResult> Reorder(
            [FromRoute] Guid boardId,
            [FromRoute] Guid statusId,
            [FromServices] ReorderStatusHandler handler,
            [FromBody] ReorderStatusRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, statusId, request, ct);
            return NoContent();
        }

        [HttpDelete("{statusId:guid}")]
        public async Task<ActionResult> Delete(
            [FromRoute] Guid boardId,
            [FromRoute] Guid statusId,
            [FromQuery] uint? version,
            [FromServices] DeleteStatusHandler handler,
            CancellationToken ct)
        {
            if (version is null)
                throw new ArgumentException("Version is required.", nameof(version));

            await handler.HandleAsync(boardId, statusId, version.Value, ct);
            return NoContent();
        }

        [HttpPatch("{statusId:guid}/active-state")]
        public async Task<ActionResult> UpdateActiveState(
            [FromRoute] Guid boardId,
            [FromRoute] Guid statusId,
            [FromServices] UpdateStatusActiveStateHandler handler,
            [FromBody] UpdateStatusActiveStateRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, statusId, request, ct);
            return NoContent();
        }
    }
}
