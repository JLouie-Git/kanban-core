using KanbanCore.Application.DTOs;
using KanbanCore.Application.Features.Projects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/projects")]
    [Authorize]
    public class ProjectsController : ControllerBase
    {
        [HttpPost]
        public async Task<ActionResult<CreateProjectResponse>> Create(
            [FromServices] CreateProjectHandler handler,
            [FromBody] CreateProjectRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return CreatedAtAction(nameof(GetMine), new { }, result);
        }

        [HttpGet]
        public async Task<ActionResult<List<OwnProjectSummary>>> GetMine(
            [FromServices] ViewProjectHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }
    }
}
