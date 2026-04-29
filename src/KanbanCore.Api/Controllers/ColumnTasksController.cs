using KanbanCore.Application.Features.Tasks.Create;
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
    }
}
