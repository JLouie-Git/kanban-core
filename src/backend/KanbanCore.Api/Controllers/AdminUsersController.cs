using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.GetDetails;
using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using KanbanCore.Application.Features.Admin.Users.Reactivate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{
    [ApiController]
    [Route("api/admin/users")]
    [Authorize]
    public sealed class AdminUsersController : ControllerBase
    {
        [HttpGet("{userId}/activities")]
        public async Task<ActionResult<AccountActivityPageResponse>> GetActivities(
            string userId,
            [FromQuery] ActivityPageRequest pagination,
            [FromQuery] ActivityFilterRequest filters,
            [FromServices] GetAccountActivitiesHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsAdminAsync(userId, pagination, ct, filters);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<PagedResponse<UserDetailsDto>>> GetAll(
            [FromQuery] GetAllUsersRequest request,
            [FromServices] GetAllUsersHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }

        [HttpGet("statistics")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<UserAccountStatisticsDto>> GetStatistics(
            [FromServices] GetUserAccountStatisticsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(ct);
            return Ok(result);
        }

        [HttpGet("registration-history")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<UserRegistrationHistoryDto>> GetRegistrationHistory(
            [FromQuery] string? range,
            [FromServices] GetUserRegistrationHistoryHandler handler,
            CancellationToken ct)
        {
            // MVC binds blank strings to null. Preserve explicit blanks for validation.
            if (range is null && Request.Query.ContainsKey(nameof(range)))
                range = string.Empty;

            var result = await handler.HandleAsync(range, ct);
            return Ok(result);
        }

        [HttpGet("lookup")]
        public async Task<ActionResult<PagedResponse<UserLookupDto>>> Lookup(
            [FromQuery] GetUserLookupRequest request,
            [FromServices] GetUserLookupHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(request, ct);
            return Ok(result);
        }

        [HttpGet("{userId}")]
        public async Task<ActionResult<UserDetailsDto>> GetDetails(
            string userId,
            [FromServices] GetUserDetailsHandler handler,
            CancellationToken ct)
        {
            var result = await handler.HandleAsync(userId, ct);
            return Ok(result);
        }

        [HttpDelete("{userId}")]
        public async Task<ActionResult> Deactivate(
            string userId,
            [FromServices] DeactivateUserHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(userId, ct);
            return NoContent();
        }

        [HttpPatch("{userId}/reactivate")]
        public async Task<ActionResult> Reactivate(
            string userId,
            [FromServices] ReactivateUserHandler handler,
            CancellationToken ct)
        {
            await handler.HandleAsync(userId, ct);
            return NoContent();
        }
    }
}
