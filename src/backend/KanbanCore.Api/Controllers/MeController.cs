using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Api.Auth;
using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;
using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Me.GetDashboardStatistics;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Application.Features.Me.ChangeEmail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/me")]
    [Authorize]
    public sealed class MeController : ControllerBase
    {
        [HttpGet("dashboard/statistics")]
        public async Task<ActionResult<DashboardStatisticsDto>> GetDashboardStatistics(
            [FromServices] GetDashboardStatisticsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpGet("dashboard/projects")]
        [ResponseCache(NoStore = true)]
        public async Task<ActionResult<IReadOnlyList<DashboardProjectDto>>> GetDashboardProjects(
            [FromServices] GetDashboardProjectsHandler handler,
            CancellationToken ct)
        {
            var projects = await handler.HandleAsync(ct);
            return Ok(projects);
        }

        [HttpGet("dashboard/projects/{projectId:guid}/outcomes")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<DashboardProjectOutcomesDto>> GetDashboardProjectOutcomes(
            [FromRoute] Guid projectId,
            [FromServices] GetDashboardProjectOutcomesHandler handler,
            CancellationToken ct)
        {
            var outcomes = await handler.HandleAsync(projectId, ct);
            return Ok(outcomes);
        }

        [HttpGet("dashboard/projects/lookup")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<PagedResponse<DashboardProjectLookupDto>>> GetDashboardProjectLookup(
            [FromQuery] PaginationRequest pagination,
            [FromQuery] string? search,
            [FromQuery] bool? recentFirst,
            [FromServices] GetDashboardProjectLookupHandler handler,
            CancellationToken ct)
        {
            var projects = await handler.HandleAsync(search, pagination, recentFirst ?? false, ct);
            return Ok(projects);
        }

        [HttpGet("dashboard/tasks")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<IReadOnlyList<DashboardTaskDto>>> GetDashboardTasks(
            [FromQuery(Name = "")] GetDashboardTasksRequest request,
            [FromServices] GetDashboardTasksHandler handler,
            CancellationToken ct)
        {
            var tasks = await handler.HandleAsync(request, ct);
            return Ok(tasks);
        }

        [HttpGet("dashboard/tasks/completion-history")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<DashboardTaskCompletionHistoryDto>> GetDashboardTaskCompletionHistory(
            [FromQuery(Name = "")] HistoryRangeRequest request,
            [FromServices] GetDashboardTaskCompletionHistoryHandler handler,
            CancellationToken ct)
        {
            var history = await handler.HandleAsync(request.Range, ct);
            return Ok(history);
        }

        [HttpGet("activities")]
        public async Task<ActionResult<AccountActivityPageResponse>> GetActivities(
            [FromQuery] ActivityPageRequest pagination,
            [FromQuery] ActivityFilterRequest filters,
            [FromServices] GetAccountActivitiesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleMineAsync(pagination, ct, filters);
            return Ok(result);
        }

        [HttpPost("change-email")]
        [EnableRateLimiting(AuthRateLimitPolicies.ChangePassword)]
        public async Task<ActionResult> ChangeEmail(
            [FromServices] ChangeMyEmailHandler handler,
            [FromBody] ChangeMyEmailRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(request, ct);
            return NoContent();
        }

        [HttpPost("email-verification")]
        [EnableRateLimiting(AuthRateLimitPolicies.EmailVerificationRequest)]
        public async Task<ActionResult> RequestEmailVerification(
            [FromServices] IEmailVerificationService service,
            [FromServices] ICurrentUser currentUser,
            CancellationToken ct)
        {
            await service.RequestAsync(currentUser.UserId, ct);
            return Accepted(new { message = "If your email needs verification, a verification email will be sent." });
        }

        [HttpGet]
        public async Task<ActionResult<GetMyProfileResponse>> Get(
            [FromServices] GetMyProfileHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpPut]
        public async Task<ActionResult> Update(
            [FromServices] UpdateMyProfileHandler handler,
            [FromBody] UpdateMyProfileRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(request, ct);
            return NoContent();
        }

        [HttpPost("change-password")]
        [EnableRateLimiting(AuthRateLimitPolicies.ChangePassword)]
        public async Task<ActionResult> ChangePassword(
            [FromServices] ChangeMyPasswordHandler handler,
            [FromServices] RefreshTokenCookie refreshTokenCookie,
            [FromBody] ChangeMyPasswordRequest request,
            CancellationToken ct)
        {
            await handler.HandleAsync(request, ct);
            refreshTokenCookie.Clear();
            return NoContent();
        }
    }
}
