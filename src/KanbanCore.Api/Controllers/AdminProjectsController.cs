using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetMembers;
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

        [HttpGet("{projectId:guid}/members")]
        public async Task<ActionResult<PagedResponse<UserDetailsDto>>> GetProjectMembers(
            [FromQuery] PaginationRequest paginationRequest,
            [FromServices] GetProjectMembersHandler handler,
            CancellationToken ct)
        {
            throw new NotImplementedException();
        }
    }
}
