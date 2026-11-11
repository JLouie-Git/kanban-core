using KanbanCore.Application.Features.Tasks.Common;
﻿using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;

namespace KanbanCore.Application.Common.Abstractions
{
    public interface IUserService
    {
        Task<PagedResponse<AvailableUserDto>> GetAvailableUsersForProjectAsync(
            Guid projectId,
            string? search,
            int page,
            int pageSize,
            CancellationToken ct);

        Task<List<ExistingUserStatusDto>> GetExistingUsersStatusAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct);

        Task<bool> UserExistsAsync(string userId, CancellationToken ct);

        Task<bool> IsActiveUserAsync(string userId, CancellationToken ct);

        Task<ExistingUserStatusDto?> GetUserStatusAsync(string userId, CancellationToken ct);

        Task<TaskAssigneeReadModel?> GetTaskAssigneeAsync(string userId, CancellationToken ct);

        Task<bool> IsAdminAsync(string userId, CancellationToken ct);

        Task<int> CountActiveAdminsAsync(CancellationToken ct);

        Task<UserAccountStatisticsDto> GetUserAccountStatisticsAsync(CancellationToken ct);

        Task<PagedResponse<UserDetailsDto>> GetAllUsersAsync(
            string? search,
            bool? isActive,
            int page,
            int pageSize,
            CancellationToken ct);

        Task<PagedResponse<UserLookupDto>> GetUserLookupAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken ct);

        Task<UserDetailsDto> GetUserDetailsAsync(string userId, CancellationToken ct);

        Task<bool> DeactivateUserAsync(string userId, CancellationToken ct);

        Task<bool> ReactivateUserAsync(string userId, CancellationToken ct);
    }
}
