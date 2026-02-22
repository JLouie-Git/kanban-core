using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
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
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<List<GetMyProjectResponse>>> GetMine(
            [FromServices] GetMyProjectHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpGet("{projectId:guid}/details")]
        public async Task<ActionResult<GetProjectDetailsResponse>> GetDetails(
            [FromServices] GetProjectDetailsHandler handler,
            Guid projectId,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, ct);
            return Ok(result);
        }
    }
}
