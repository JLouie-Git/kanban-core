using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects/{projectId:guid}/boards")]
    [Authorize]
    public class BoardsController : ControllerBase
    {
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
    }
}
