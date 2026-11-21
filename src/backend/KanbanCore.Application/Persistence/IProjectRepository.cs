using KanbanCore.Application.Features.Projects.Common;
﻿using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Projects.GetStatistics;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IProjectRepository
    {
        Task AddAsync(Project project, CancellationToken ct);
        Task<bool> ProjectNameExistsForOwnerAsync(string ownerUserId, string name, CancellationToken ct);
        Task<PagedResponse<ProjectListItemReadModel>> GetMyProjectOverviewsAsync(
            string userId,
            int page,
            int pageSize,
            bool ownedByMe,
            bool? isActive,
            string? search,
            CancellationToken ct);
        Task<IReadOnlyList<DashboardProjectDto>> GetRecentProjectsForActiveMemberAsync(
            string userId, int limit, CancellationToken ct);
        Task<PagedResponse<DashboardProjectLookupDto>> GetDashboardProjectLookupAsync(
            string userId, string? search, int page, int pageSize, bool recentFirst, CancellationToken ct);
        Task<Project?> GetByIdForOwnedProjectAsync(Guid projectId, string userId, CancellationToken ct);
        Task<Project?> GetProjectOverviewForUserAsync(Guid projectId, string userId, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
        void SetOriginalXmin(Project project, uint version);
        Task<bool> CanAccessProjectAsync(Guid projectId, string userId, CancellationToken ct);
        Task<ProjectAccessReadModel?> GetProjectAccessAsync(
            Guid projectId, string userId, CancellationToken ct);
        Task<bool> IsProjectOwnerAsync(Guid projectId, string userId, CancellationToken ct);
        Task<(bool Exists, bool IsActive)> GetProjectStatusAsync(Guid projectId, CancellationToken ct);
        Task<Project?> GetByIdForOwnedProjectWithMembersAsync(Guid projectId, string userId, CancellationToken ct);
        Task<Project?> GetByIdForOwnedProjectWithMembersNoTrackingAsync(Guid projectId, string userId, CancellationToken ct);
        Task<ProjectStatisticsDto> GetProjectStatisticsAsync(CancellationToken ct);
        Task<Dictionary<DateOnly, long>> CountProjectCreationsByPeriodAsync(
            DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct);
        Task<PagedResponse<ProjectDetailsDto>> GetAllProjectsAsync(
            string? search,
            bool? isActive,
            string? ownerId,
            int page,
            int pageSize,
            CancellationToken ct);
        Task<PagedResponse<ProjectLookupDto>> GetProjectLookupAsync(string? search, int page, int pageSize, CancellationToken ct);
        Task<ProjectDetailsDto?> GetProjectDetailsAsAdminAsync(Guid projectId, CancellationToken ct);
        Task<Project?> GetProjectWithMembersAsync(Guid projectId, CancellationToken ct);
        Task<Project?> GetProjectOverviewAsync(Guid projectId, CancellationToken ct);
        Task<IReadOnlyList<ActiveOwnedProjectDto>> GetActiveProjectsOwnedByUserAsync(string userId, CancellationToken ct);
    }
}
