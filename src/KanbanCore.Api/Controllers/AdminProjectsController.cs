using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.AdminProjects.GetAll;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("admin/projects")]
    [Authorize]
    public class AdminProjectsController : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<PagedResponse<ProjectDetailsDto>>> GetAll(
            [FromQuery] PaginationRequest paginationRequest,
            [FromServices] GetAllProjectsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(paginationRequest, ct);
            return Ok(result);
        }
    }
}
