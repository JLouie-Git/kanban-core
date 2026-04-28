using KanbanCore.Application.Features.Statuses.Create;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/boards/{boardId:guid}/statuses")]
    [Authorize]
    public sealed class StatusesController : ControllerBase
    {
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
    }
}
