using KanbanCore.Application.Features.Columns.Create;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/boards/{boardId:guid}/columns")]
    [Authorize]
    public sealed class ColumnsController : ControllerBase
    {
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
    }
}
