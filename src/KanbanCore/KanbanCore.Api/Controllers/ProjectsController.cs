using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Update;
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
            Guid projectId,
            [FromServices] GetProjectDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, ct);
            return Ok(result);
        }

        [HttpPut("{projectId:guid}")]
        public async Task<ActionResult<UpdateProjectResponse>> Update(
            Guid projectId,
            [FromServices] UpdateProjectHandler handler,
            [FromBody] UpdateProjectRequest request,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(projectId, request, ct);
            return Ok(result);
        }
    }
}
