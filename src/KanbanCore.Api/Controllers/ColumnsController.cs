using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.Columns.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/boards/{boardId:guid}/columns")]
    [Authorize]
    public sealed class ColumnsController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<GetColumnListItemResponse>>> GetList(
            [FromRoute] Guid boardId,
            [FromServices] GetColumnsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, ct);
            return Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult<CreateColumnResponse>> Create(
            [FromRoute] Guid boardId,
            [FromServices] CreateColumnHandler handler,
            [FromBody] CreateColumnRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(boardId, request, ct);
            return Ok(result);
        }

        [HttpPut("{columnId:guid}")]
        public async Task<ActionResult> Update(
            [FromRoute] Guid boardId,
            [FromRoute] Guid columnId,
            [FromServices] UpdateColumnHandler handler,
            [FromBody] UpdateColumnRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(boardId, columnId, request, ct);
            return NoContent();
        }
    }
}
