using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Enums;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Constants;
using Npgsql;
using System.Data;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class ProjectMemberRepository : IProjectMemberRepository
    {
        private readonly int _maxMembershipsPerUser;
        private readonly KanbanDbContext _kanbanDbContext;
        private readonly AppDbContext _appDbContext;

        public ProjectMemberRepository(
            KanbanDbContext kanbanDbContext,
            AppDbContext appDbContext,
            IOptions<ProjectOptions> projectOptions)
        {
            _maxMembershipsPerUser = projectOptions.Value.MaxMembershipsPerUser;
            _kanbanDbContext = kanbanDbContext;
            _appDbContext = appDbContext;
        }

        public Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForActiveMemberAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId && pm.IsActive);

            return GetProjectMembersFromQueryAsync(baseQuery, page, pageSize, isActive, search, ct);
        }

        public Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForOwnerAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId);

            return GetProjectMembersFromQueryAsync(baseQuery, page, pageSize, isActive, search, ct);
        }

        public Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersForAdminAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId);

            return GetProjectMembersFromQueryAsync(baseQuery, page, pageSize, isActive, search, ct);
        }

        public Task<PagedResponse<ProjectMemberReadModel>> GetOwnerTransferCandidatesAsync(
            Guid projectId,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm =>
                    pm.ProjectId == projectId &&
                    pm.UserId != pm.Project.OwnerUserId &&
                    pm.ProjectRole != ProjectRoles.Owner);

            return GetProjectMembersFromQueryAsync(baseQuery, page, pageSize, isActive, search, ct, requireActiveUsers: true);
        }

        public async Task<bool> HasReachedProjectLimitAsync(string userId, CancellationToken ct)
            => await GetJoinedProjectCountsAsync(userId, ct) >= _maxMembershipsPerUser;

        public async Task<HashSet<string>> GetUserIdsAtProjectLimitAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct)
        {
            var counts = await GetJoinedProjectCountsAsync(userIds, ct);
            return counts
                .Where(count => count.Value >= _maxMembershipsPerUser)
                .Select(count => count.Key)
                .ToHashSet();
        }

        public async Task<Dictionary<string, int>> GetJoinedProjectCountsAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct)
        {
            if (userIds.Count == 0)
                return new Dictionary<string, int>();

            return await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.IsActive && userIds.Contains(pm.UserId))
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking().Where(p => p.IsActive),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, p) => new { pm.UserId, pm.ProjectId, p.OwnerUserId }
                )
                .Where(x => x.OwnerUserId != x.UserId)
                .GroupBy(x => x.UserId)
                .Select(g => new
                {
                    UserId = g.Key,
                    Count = g.Select(x => x.ProjectId).Distinct().Count()
                })
                .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);
        }

        public async Task<List<string>> GetUserIdsNotCurrentlyActiveMembersAsync(
            Guid projectId, 
            IReadOnlyCollection<string> userIds, 
            CancellationToken ct)
        {
            var requestedIds = userIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToHashSet();

            if (requestedIds.Count == 0)
                return new List<string>();

            var existingMemberIds = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId &&
                     pm.IsActive &&
                     requestedIds.Contains(pm.UserId))
                .Select(pm => pm.UserId)
                .ToListAsync(ct);

            return requestedIds
                .Except(existingMemberIds)
                .ToList();
        }

        public async Task<bool> IsProjectMember(Guid projectId, string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.ProjectMembers
                .AnyAsync(pm => 
                    pm.ProjectId == projectId && 
                    pm.UserId == userId && 
                    pm.IsActive, ct
                );
        }

        public async Task<int> GetJoinedProjectCountsAsync(string userId, CancellationToken ct)
        {
            return await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.UserId == userId && pm.IsActive)
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking().Where(p => p.IsActive),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, p) => new { pm.UserId, pm.ProjectId, p.OwnerUserId }
                )
                .Where(x => x.OwnerUserId != x.UserId)
                .Select(x => x.ProjectId)
                .Distinct()
                .CountAsync(ct);
        }

        public Task<bool> AddMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null)
        {
            return SaveMembershipChangeIfWithinProjectLimitAsync(
                project,
                userId,
                _maxMembershipsPerUser,
                MembershipChange.Add,
                ct, recordActivity, activityId);
        }

        public Task<bool> RejoinMemberIfWithinProjectLimitAsync(
            Project project,
            string userId,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null)
        {
            return SaveMembershipChangeIfWithinProjectLimitAsync(
                project,
                userId,
                _maxMembershipsPerUser,
                MembershipChange.Rejoin,
                ct, recordActivity, activityId);
        }

        public async Task TransferOwnershipWithDemotedOwnerLimitAsync(
            Project project,
            string newOwnerId,
            bool transferAsAdmin,
            CancellationToken ct,
            Action<Project, string>? recordActivity = null,
            Guid? activityId = null)
        {
            if ((recordActivity is null) != (activityId is null))
                throw new ArgumentException("Activity recording and its verification ID must be supplied together.");

            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();

            // Read the persisted owner before deciding which membership guards to acquire.
            var persistedOwnerId = await strategy.ExecuteAsync(() =>
                _kanbanDbContext.Projects
                    .AsNoTracking()
                    .Where(currentProject => currentProject.Id == project.Id)
                    .Select(currentProject => currentProject.OwnerUserId)
                    .SingleAsync(ct));

            var ownerIdsRequiringGuards = new[]
            {
                project.OwnerUserId,
                persistedOwnerId,
                newOwnerId
            }.Distinct();

            foreach (var ownerId in ownerIdsRequiringGuards) {
                await strategy.ExecuteAsync(() => EnsureMembershipLimitGuardExistsAsync(ownerId, ct));
            }

            if (_kanbanDbContext.Database.IsRelational())
            {
                _appDbContext.Database.SetDbConnection(
                    _kanbanDbContext.Database.GetDbConnection());
            }

            try {
                await TransferOwnershipInTransactionAsync(strategy, project, newOwnerId, transferAsAdmin,
                    _maxMembershipsPerUser, ct, recordActivity, activityId);
            } catch {
                if (activityId.HasValue)
                    _kanbanDbContext.ChangeTracker.Clear();
                throw;
            }
        }

        public Task<bool> ReactivateProjectWithMemberLimitAsync(
            Project project,
            CancellationToken ct,
            Action<Project>? recordActivity = null,
            Guid? activityId = null)
        {
            if ((recordActivity is null) != (activityId is null))
                throw new ArgumentException("Activity recording and its verification ID must be supplied together.");

            return ReactivateProjectInTransactionAsync(project, _maxMembershipsPerUser, ct, recordActivity, activityId);
        }

        private async Task<bool> ReactivateProjectInTransactionAsync(
            Project project,
            int maxProjects,
            CancellationToken ct,
            Action<Project>? recordActivity,
            Guid? activityId)
        {
            var requestedVersion = _kanbanDbContext.Entry(project)
                .Property(currentProject => currentProject.Version)
                .OriginalValue;
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;

            uint? reactivationVersion = null;

            // Recheck membership limits and activate the project within each transaction attempt.
            async Task<bool> ReactivateProjectAsync(Project targetProject, CancellationToken transactionCt)
            {
                reactivationVersion = null;
                var projectForAttempt = await GetProjectForAttemptAsync(targetProject, attempt++ > 0, transactionCt);
                if (projectForAttempt.IsActive)
                    return false;

                _kanbanDbContext.Entry(projectForAttempt)
                    .Property(currentProject => currentProject.Version)
                    .OriginalValue = requestedVersion;
                var projectSnapshot = ProjectMutationSnapshot.Capture(projectForAttempt);

                var activeNonOwnerUserIds = projectForAttempt.Members
                    .Where(m => m.IsActive && m.UserId != projectForAttempt.OwnerUserId)
                    .Select(m => m.UserId)
                    .Distinct()
                    .OrderBy(userId => userId)
                    .ToList();

                foreach (var userId in activeNonOwnerUserIds)
                    await EnsureMembershipLimitGuardExistsAsync(userId, transactionCt);


                foreach (var userId in activeNonOwnerUserIds)
                    await LockExistingMembershipLimitGuardForUserAsync(userId, transactionCt);

                foreach (var userId in activeNonOwnerUserIds)
                {
                    var currentProjects = await GetJoinedProjectCountsAsync(userId, transactionCt);
                    if (currentProjects >= maxProjects)
                        projectForAttempt.RemoveMember(userId);
                }

                try
                {
                    projectForAttempt.Activate();
                    recordActivity?.Invoke(projectForAttempt);
                    await SaveChangesAsync(transactionCt);
                    reactivationVersion = projectForAttempt.Version;
                    return true;
                }
                catch
                {
                    RestoreProjectMutationSnapshot(projectSnapshot);
                    throw;
                }
            }

            // Prefer the exact history record; standalone calls verify this attempt's saved version.
            Task<bool> VerifyReactivationCommittedAsync(Project targetProject, CancellationToken verificationCt)
            {
                if (activityId.HasValue)
                    return _kanbanDbContext.Activities.AsNoTracking()
                        .AnyAsync(activity => activity.Id == activityId.Value, verificationCt);

                if (reactivationVersion is null)
                    return Task.FromResult(false);

                return _kanbanDbContext.Projects
                    .AsNoTracking()
                    .AnyAsync(current =>
                        current.Id == targetProject.Id &&
                        current.IsActive &&
                        current.Version == reactivationVersion.Value,
                        verificationCt);
            }

            try {
                return await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                    strategy: strategy,
                    state: project,
                    operation: ReactivateProjectAsync,
                    verifySucceeded: VerifyReactivationCommittedAsync,
                    beginTransaction: (context, transactionCt) => context.Database.BeginTransactionAsync(transactionCt),
                    cancellationToken: ct);
            } catch {
                // Discard abandoned history and mutations after a failed save or commit.
                if (activityId.HasValue)
                    _kanbanDbContext.ChangeTracker.Clear();
                throw;
            }
        }

        private async Task<PagedResponse<ProjectMemberReadModel>> GetProjectMembersFromQueryAsync(
            IQueryable<ProjectMember> baseQuery,
            int page,
            int pageSize,
            bool? isActive,
            string? search,
            CancellationToken ct,
            bool requireActiveUsers = false)
        {
            baseQuery = ApplyStatusFilter(baseQuery, isActive);
            search = search?.Trim();

            if (requireActiveUsers) {
                baseQuery = await FilterMembersWithActiveUsersAsync(baseQuery, ct);
            }

            if (!string.IsNullOrWhiteSpace(search)) {
                baseQuery = await ApplyMemberSearchAsync(baseQuery, search, ct);
            }

            var totalCount = await baseQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var members = await baseQuery
                .OrderByDescending(pm => pm.IsActive)
                .ThenByDescending(pm => pm.JoinedAt)
                .ThenBy(pm => pm.UserId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            var userIds = members
                .Select(m => m.UserId)
                .Distinct()
                .ToList();

            var users = await _appDbContext.Users
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.DisplayName,
                    u.UserName,
                    u.Email
                })
                .ToDictionaryAsync(u => u.Id, ct);

            var items = members
                .Select(pm =>
                {
                    users.TryGetValue(pm.UserId, out var user);
                    return new ProjectMemberReadModel(
                        pm.UserId,
                        user?.DisplayName,
                        user?.UserName ?? string.Empty,
                        user?.Email ?? string.Empty,
                        pm.ProjectRole,
                        pm.JoinedAt,
                        pm.LeftAt,
                        pm.IsActive
                    );
                })
                .ToList();

            return new PagedResponse<ProjectMemberReadModel>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages
            );
        }

        private async Task<IQueryable<ProjectMember>> FilterMembersWithActiveUsersAsync(
            IQueryable<ProjectMember> membersQuery,
            CancellationToken ct)
        {
            var projectMemberUserIds = await membersQuery
                .Select(pm => pm.UserId)
                .Distinct()
                .ToListAsync(ct);

            List<string> activeUserIds;
            if (projectMemberUserIds.Count == 0) {
                activeUserIds = new List<string>();
            } else {
                activeUserIds = await _appDbContext.Users
                    .AsNoTracking()
                    .Where(u => projectMemberUserIds.Contains(u.Id) && u.IsActive)
                    .Select(u => u.Id)
                    .ToListAsync(ct);
            }

            return membersQuery.Where(pm => activeUserIds.Contains(pm.UserId));
        }

        private async Task<IQueryable<ProjectMember>> ApplyMemberSearchAsync(
            IQueryable<ProjectMember> membersQuery,
            string search,
            CancellationToken ct)
        {
            var normalizedSearch = UserSearchNormalizer.Normalize(search);
            var projectMemberUserIds = await membersQuery
                .Select(pm => pm.UserId)
                .Distinct()
                .ToListAsync(ct);

            List<string> matchingUserIds;
            if (projectMemberUserIds.Count == 0) {
                matchingUserIds = new List<string>();
            } else {
                matchingUserIds = await _appDbContext.Users
                    .AsNoTracking()
                    .Where(u =>
                        projectMemberUserIds.Contains(u.Id) &&
                        ((u.DisplayName != null && u.DisplayName.ToUpper().Contains(normalizedSearch)) ||
                        (u.NormalizedUserName != null && u.NormalizedUserName.Contains(normalizedSearch)) ||
                        (u.NormalizedEmail != null && u.NormalizedEmail.Contains(normalizedSearch))))
                    .Select(u => u.Id)
                    .ToListAsync(ct);
            }

            return membersQuery.Where(pm =>
                matchingUserIds.Contains(pm.UserId) ||
                pm.ProjectRole.ToUpper().Contains(normalizedSearch));
        }

        private async Task TransferOwnershipInTransactionAsync(
            IExecutionStrategy strategy,
            Project project,
            string newOwnerId,
            bool transferAsAdmin,
            int maxProjects,
            CancellationToken ct,
            Action<Project, string>? recordActivity,
            Guid? activityId)
        {
            var attempt = 0;
            uint? transferVersion = null;

            // Recheck the target user and demoted owner's limit before transferring ownership.
            async Task<bool> ExecuteTransferAsync((Project Project, string NewOwnerId) state, CancellationToken transactionCt)
            {
                transferVersion = null;
                var projectForAttempt = await GetProjectForAttemptAsync(
                    state.Project,
                    attempt++ > 0,
                    transactionCt);
                var projectSnapshot = ProjectMutationSnapshot.Capture(projectForAttempt);
                var previousOwnerId = projectForAttempt.OwnerUserId;
                await EnsureMembershipLimitGuardExistsAsync(
                    previousOwnerId,
                    transactionCt);

                if (_appDbContext.Database.IsRelational())
                {
                    await _appDbContext.Database.UseTransactionAsync(
                        _kanbanDbContext.Database.CurrentTransaction!.GetDbTransaction(),
                        transactionCt);
                }

                try
                {
                    await ThrowIfTargetUserIsInactiveAsync(state.NewOwnerId, transactionCt);
                    await LockExistingMembershipLimitGuardForUserAsync(previousOwnerId, transactionCt);

                    var currentProjects = await GetJoinedProjectCountsAsync(previousOwnerId, transactionCt);
                    var projectedProjectsAfterDemotion = currentProjects + (projectForAttempt.IsActive ? 1 : 0);
                    var deactivateDemotedOwners = projectedProjectsAfterDemotion > maxProjects;

                    if (transferAsAdmin)
                        projectForAttempt.TransferOwnershipAsAdmin(state.NewOwnerId, deactivateDemotedOwners);
                    else
                        projectForAttempt.TransferOwnership(state.NewOwnerId, deactivateDemotedOwners);

                    recordActivity?.Invoke(projectForAttempt, previousOwnerId);
                    await SaveChangesAsync(transactionCt);

                    // If commit acknowledgement is lost, use the saved version to confirm that this transaction committed successfully.
                    // Checking only the owner could wrongly attribute another administrator's transfer to this request.
                    transferVersion = projectForAttempt.Version;
                    return true;
                }
                catch
                {
                    RestoreProjectMutationSnapshot(projectSnapshot);
                    throw;
                }
                finally
                {
                    if (_appDbContext.Database.IsRelational())
                        await _appDbContext.Database.UseTransactionAsync(null, transactionCt);
                }
            }

            // Verify the exact activity; standalone callers fall back to this attempt's saved version.
            async Task<bool> VerifyTransferCommittedAsync((Project Project, string NewOwnerId) state, CancellationToken verificationCt)
            {
                _kanbanDbContext.ChangeTracker.Clear();
                if (activityId.HasValue)
                    return await _kanbanDbContext.Activities.AsNoTracking()
                        .AnyAsync(activity => activity.Id == activityId.Value, verificationCt);
                if (transferVersion is null)
                    return false;
                return await _kanbanDbContext.Projects
                    .AsNoTracking()
                    .AnyAsync(currentProject =>
                        currentProject.Id == state.Project.Id &&
                        currentProject.OwnerUserId == state.NewOwnerId &&
                        currentProject.Version == transferVersion.Value,
                        verificationCt);
            }

            await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                strategy: strategy,
                state: (project, newOwnerId),
                operation: ExecuteTransferAsync,
                verifySucceeded: VerifyTransferCommittedAsync,
                beginTransaction: (context, transactionCt) =>
                    context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                cancellationToken: ct);
        }

        private async Task ThrowIfTargetUserIsInactiveAsync(
            string userId,
            CancellationToken ct)
        {
            var isActive = await _appDbContext.Users
                .AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => user.IsActive)
                .SingleOrDefaultAsync(ct);

            if (!isActive)
                throw new InvalidOperationException("Target user is inactive.");
        }

        private async Task<bool> SaveMembershipChangeIfWithinProjectLimitAsync(
            Project project,
            string userId,
            int maxProjects,
            MembershipChange change,
            CancellationToken ct,
            Action<Project>? recordActivity,
            Guid? activityId)
        {
            if ((recordActivity is null) != (activityId is null))
                throw new ArgumentException("Activity recording and its verification ID must be supplied together.");

            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;

            await strategy.ExecuteAsync(() => EnsureMembershipLimitGuardExistsAsync(userId, ct));

            if (_kanbanDbContext.Database.IsRelational())
            {
                _appDbContext.Database.SetDbConnection(
                    _kanbanDbContext.Database.GetDbConnection());
            }

            // Recheck eligibility under the membership guard before saving the change.
            async Task<bool> ExecuteMembershipChangeAsync(
                (Project Project, string UserId, int MaxProjects, MembershipChange Change) state,
                CancellationToken transactionCt)
            {
                var projectForAttempt = await GetProjectForAttemptAsync(
                    state.Project,
                    attempt++ > 0,
                    transactionCt);
                if (_appDbContext.Database.IsRelational())
                {
                    await _appDbContext.Database.UseTransactionAsync(
                        _kanbanDbContext.Database.CurrentTransaction!.GetDbTransaction(),
                        transactionCt);
                }

                try
                {
                    await ThrowIfTargetUserIsInactiveAsync(state.UserId, transactionCt);
                    await LockExistingMembershipLimitGuardForUserAsync(
                        state.UserId,
                        transactionCt);
                    await ThrowIfProjectMembershipIsAlreadyActiveAsync(
                        projectForAttempt.Id,
                        state.UserId,
                        transactionCt);

                    var currentProjects = await GetJoinedProjectCountsAsync(
                        state.UserId,
                        transactionCt);
                    if (currentProjects >= state.MaxProjects)
                        return false;

                    ApplyMembershipChange(projectForAttempt, state.UserId, state.Change);
                    recordActivity?.Invoke(projectForAttempt);
                    await SaveChangesAsync(transactionCt);
                }
                catch
                {
                    RollBackPendingMembershipChange(
                        projectForAttempt,
                        state.UserId,
                        state.Change);
                    throw;
                }
                finally
                {
                    if (_appDbContext.Database.IsRelational())
                        await _appDbContext.Database.UseTransactionAsync(null, transactionCt);
                }

                return true;
            }

            // Confirm this exact event after an uncertain commit.
            Task<bool> VerifyMembershipCommittedAsync(
                (Project Project, string UserId, int MaxProjects, MembershipChange Change) state,
                CancellationToken verificationCt)
            {
                if (activityId.HasValue)
                    return _kanbanDbContext.Activities.AsNoTracking()
                        .AnyAsync(activity => activity.Id == activityId.Value, verificationCt);
                return MembershipChangeWasCommittedAsync(state.Project.Id, state.UserId, verificationCt);
            }

            try {
                return await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                    strategy: strategy,
                    state: (Project: project, UserId: userId, MaxProjects: maxProjects, Change: change),
                    operation: ExecuteMembershipChangeAsync,
                    verifySucceeded: VerifyMembershipCommittedAsync,
                    beginTransaction: (context, transactionCt) =>
                        context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                    cancellationToken: ct);
            } catch {
                if (activityId.HasValue)
                    _kanbanDbContext.ChangeTracker.Clear();
                throw;
            }
        }

        private async Task<bool> MembershipChangeWasCommittedAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            _kanbanDbContext.ChangeTracker.Clear();

            var membershipIsActive = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .AnyAsync(member =>
                    member.ProjectId == projectId &&
                    member.UserId == userId &&
                    member.IsActive,
                    ct);

            if (!membershipIsActive)
                return false;

            return await _appDbContext.Users
                .AsNoTracking()
                .AnyAsync(user => user.Id == userId && user.IsActive, ct);
        }

        private async Task<Project> GetProjectForAttemptAsync(
            Project project,
            bool isRetry,
            CancellationToken ct)
        {
            if (!isRetry &&
                _kanbanDbContext.Entry(project).State != EntityState.Detached)
            {
                return project;
            }

            _kanbanDbContext.ChangeTracker.Clear();

            return await _kanbanDbContext.Projects
                .Include(currentProject => currentProject.Members)
                .SingleAsync(currentProject => currentProject.Id == project.Id, ct);
        }

        private async Task ThrowIfProjectMembershipIsAlreadyActiveAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
        {
            var isAlreadyActiveMember = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .AnyAsync(pm =>
                    pm.ProjectId == projectId &&
                    pm.UserId == userId &&
                    pm.IsActive,
                    ct);

            if (isAlreadyActiveMember)
                throw new ConflictException("User is already a member of this project.");
        }

        private void RollBackPendingMembershipChange(Project project, string userId, MembershipChange change)
        {
            switch (change)
            {
                case MembershipChange.Add:
                    RemovePendingAddedMembership(project, userId);
                    break;
                case MembershipChange.Rejoin:
                    RollBackPendingRejoin(project, userId);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(change), change, "Unsupported membership change.");
            }
        }

        private void RemovePendingAddedMembership(Project project, string userId)
        {
            var membersToRemove = project.Members
                .Where(member => member.UserId == userId)
                .ToList();

            foreach (var member in membersToRemove)
            {
                var entry = _kanbanDbContext.Entry(member);
                if (entry.State != EntityState.Detached)
                    entry.State = EntityState.Detached;

                project.Members.Remove(member);
            }
        }

        private void RollBackPendingRejoin(Project project, string userId)
        {
            var member = project.Members.FirstOrDefault(m => m.UserId == userId);
            if (member?.IsActive != true)
                return;

            member.Leave();
            var entry = _kanbanDbContext.Entry(member);

            if (entry.State != EntityState.Detached)
                entry.State = EntityState.Unchanged;
        }

        private void RestoreProjectMutationSnapshot(ProjectMutationSnapshot snapshot)
        {
            var projectEntry = _kanbanDbContext.Entry(snapshot.Project);
            projectEntry.CurrentValues[nameof(Project.OwnerUserId)] = snapshot.OwnerUserId;
            projectEntry.CurrentValues[nameof(Project.IsActive)] = snapshot.IsActive;
            projectEntry.CurrentValues[nameof(Project.DeactivatedAt)] = snapshot.DeactivatedAt;
            projectEntry.CurrentValues[nameof(Project.UpdatedAt)] = snapshot.UpdatedAt;

            var capturedMemberIds = snapshot.Members
                .Select(member => member.Member.UserId)
                .ToHashSet();

            var addedMembers = snapshot.Project.Members
                .Where(member => !capturedMemberIds.Contains(member.UserId))
                .ToList();

            foreach (var member in addedMembers)
            {
                var memberEntry = _kanbanDbContext.Entry(member);
                if (memberEntry.State != EntityState.Detached)
                    memberEntry.State = EntityState.Detached;

                snapshot.Project.Members.Remove(member);
            }

            foreach (var memberSnapshot in snapshot.Members)
            {
                var memberEntry = _kanbanDbContext.Entry(memberSnapshot.Member);
                memberEntry.CurrentValues[nameof(ProjectMember.ProjectRole)] = memberSnapshot.ProjectRole;
                memberEntry.CurrentValues[nameof(ProjectMember.IsActive)] = memberSnapshot.IsActive;
                memberEntry.CurrentValues[nameof(ProjectMember.LeftAt)] = memberSnapshot.LeftAt;
            }
        }

        private async Task EnsureMembershipLimitGuardExistsAsync(string userId, CancellationToken ct)
        {
            var exists = await _kanbanDbContext.ProjectMembershipLimitGuards
                .AsNoTracking()
                .AnyAsync(x => x.UserId == userId, ct);

            if (exists)
                return;

            _kanbanDbContext.ProjectMembershipLimitGuards.Add(new ProjectMembershipLimitGuard(userId));

            try {
                await SaveChangesAsync(ct);
            } catch (ConflictException) {
                DetachPendingAddedMembershipLimitGuard(userId);
            }
        }

        private async Task LockExistingMembershipLimitGuardForUserAsync(string userId, CancellationToken ct)
        {
            var guard = await _kanbanDbContext.ProjectMembershipLimitGuards
                .SingleAsync(x => x.UserId == userId, ct);

            guard.Touch();
            _kanbanDbContext.Entry(guard)
                .Property(x => x.UpdatedAt)
                .IsModified = true;

            await SaveChangesAsync(ct);
        }

        private void DetachPendingAddedMembershipLimitGuard(string userId)
        {
            var pendingGuardEntries = _kanbanDbContext.ChangeTracker
                .Entries<ProjectMembershipLimitGuard>()
                .Where(entry =>
                    entry.State == EntityState.Added &&
                    entry.Entity.UserId == userId)
                .ToList();

            foreach (var entry in pendingGuardEntries)
                entry.State = EntityState.Detached;
        }

        private async Task SaveChangesAsync(CancellationToken ct)
        {
            try {
                await _kanbanDbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("Project was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                var message = pgEx.ConstraintName switch {
                    "PK_ProjectMembers" => "User is already a member of this project.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        private static void ApplyMembershipChange(Project project, string userId, MembershipChange change)
        {
            switch (change)
            {
                case MembershipChange.Add:
                    project.AddMember(userId);
                    break;
                case MembershipChange.Rejoin:
                    project.RejoinMember(userId);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(change), change, "Unsupported membership change.");
            }
        }

        private static IQueryable<ProjectMember> ApplyStatusFilter(
            IQueryable<ProjectMember> query,
            bool? isActive)
        {
            return isActive switch
            {
                true => query.Where(pm => pm.IsActive),
                false => query.Where(pm => !pm.IsActive),
                _ => query
            };
        }
        private sealed record ProjectMutationSnapshot(
            Project Project,
            string OwnerUserId,
            bool IsActive,
            DateTime? DeactivatedAt,
            DateTime UpdatedAt,
            IReadOnlyList<ProjectMemberSnapshot> Members)
        {
            public static ProjectMutationSnapshot Capture(Project project)
            {
                var members = project.Members
                    .Select(ProjectMemberSnapshot.Capture)
                    .ToList();

                return new ProjectMutationSnapshot(
                    project,
                    project.OwnerUserId,
                    project.IsActive,
                    project.DeactivatedAt,
                    project.UpdatedAt,
                    members);
            }
        }

        private sealed record ProjectMemberSnapshot(
            ProjectMember Member,
            string ProjectRole,
            bool IsActive,
            DateTime? LeftAt)
        {
            public static ProjectMemberSnapshot Capture(ProjectMember member)
                => new ProjectMemberSnapshot(
                    member,
                    member.ProjectRole,
                    member.IsActive,
                    member.LeftAt);
        }

    }
}
