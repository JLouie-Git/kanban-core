using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using System.Data;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class UserService : IUserService
    {
        private readonly ICurrentUser _currentUser;
        private readonly int _maxMembershipsPerUser;
        private readonly KanbanDbContext _kanbanDbContext;
        private readonly AppDbContext _appDbContext;

        public UserService(
            KanbanDbContext kanbanDbContext,
            AppDbContext appDbContext,
            IOptions<ProjectOptions> projectOptions,
            ICurrentUser currentUser)
        {
            _currentUser = currentUser;
            _maxMembershipsPerUser = projectOptions.Value.MaxMembershipsPerUser;
            _kanbanDbContext = kanbanDbContext;
            _appDbContext = appDbContext;
        }

        public async Task<PagedResponse<AvailableUserDto>> GetAvailableUsersForProjectAsync(
            Guid projectId,
            string? search,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            search = search?.Trim();

            var activeMemberUserIds = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.ProjectId == projectId && pm.IsActive)
                .Select(pm => pm.UserId)
                .ToListAsync(ct);

            var usersWithTooManyProjects = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Where(pm => pm.IsActive)
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking().Where(p => p.IsActive),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, p) => new { pm.UserId, pm.ProjectId, p.OwnerUserId }
                )
                .Where(x => x.OwnerUserId != x.UserId)
                .GroupBy(x => x.UserId)
                .Where(g => g.Select(x => x.ProjectId).Distinct().Count() >= _maxMembershipsPerUser)
                .Select(g => g.Key)
                .ToListAsync(ct);

            var excludeUserIds = activeMemberUserIds
                .Concat(usersWithTooManyProjects)
                .Distinct()
                .ToList();

            var query = _appDbContext.Users
                .AsNoTracking()
                .Where(u =>
                    u.IsActive &&
                    !excludeUserIds.Contains(u.Id));

            if (!string.IsNullOrWhiteSpace(search)) {
                var terms = search?
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    ?? Array.Empty<string>();

                foreach (var term in terms) {
                    var pattern = $"%{term}%";

                    query = query.Where(u =>
                        (u.UserName != null && EF.Functions.ILike(u.UserName, pattern)) ||
                        (u.Email != null && EF.Functions.ILike(u.Email, pattern)) ||
                        (u.DisplayName != null && EF.Functions.ILike(u.DisplayName, pattern))
                    );
                }
            }

            var totalCount = await query.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await query
                .OrderBy(u => u.DisplayName ?? u.UserName)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new AvailableUserDto(
                    u.Id,
                    u.DisplayName,
                    u.Email!,
                    u.UserName))
                .ToListAsync(ct);

            return new PagedResponse<AvailableUserDto>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages
            );
        }

        public Task<List<ExistingUserStatusDto>> GetExistingUsersStatusAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct)
        {
            return _appDbContext.Users.AsNoTracking()
                .Where(user => userIds.Contains(user.Id))
                .Select(user => new ExistingUserStatusDto(
                    user.Id,
                    user.IsActive,
                    _appDbContext.UserRoles.Any(userRole => userRole.UserId == user.Id &&
                        _appDbContext.Roles.Any(role => role.Id == userRole.RoleId && role.Name == ApplicationUserRoles.Admin))))
                .ToListAsync(ct);
        }

        public Task<bool> UserExistsAsync(string userId, CancellationToken ct)
            => _appDbContext.Users.AsNoTracking().AnyAsync(u => u.Id == userId, ct);

        public Task<bool> IsActiveUserAsync(string userId, CancellationToken ct)
            => _appDbContext.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive, ct);

        public Task<ExistingUserStatusDto?> GetUserStatusAsync(string userId, CancellationToken ct)
        {
            return _appDbContext.Users.AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => new ExistingUserStatusDto(
                    user.Id,
                    user.IsActive,
                    _appDbContext.UserRoles.Any(userRole => userRole.UserId == user.Id &&
                        _appDbContext.Roles.Any(role => role.Id == userRole.RoleId && role.Name == ApplicationUserRoles.Admin))))
                .SingleOrDefaultAsync(ct);
        }

        public Task<TaskAssigneeReadModel?> GetTaskAssigneeAsync(string userId, CancellationToken ct)
            => _appDbContext.Users.AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => new TaskAssigneeReadModel(
                    user.Id, user.IsActive, user.DisplayName, user.UserName))
                .SingleOrDefaultAsync(ct);

        public Task<bool> IsAdminAsync(string userId, CancellationToken ct)
        {
            return _appDbContext.UserRoles
                .AsNoTracking()
                .Join(
                    _appDbContext.Roles.AsNoTracking(),
                    userRole => userRole.RoleId,
                    role => role.Id,
                    (userRole, role) => new { userRole.UserId, role.Name }
                )
                .AnyAsync(x => x.UserId == userId && x.Name == ApplicationUserRoles.Admin, ct);
        }

        public Task<int> CountActiveAdminsAsync(CancellationToken ct)
        {
            return _appDbContext.Users
                .AsNoTracking()
                .Where(u => u.IsActive)
                .Join(
                    _appDbContext.UserRoles.AsNoTracking(),
                    user => user.Id,
                    userRole => userRole.UserId,
                    (user, userRole) => new { user.Id, userRole.RoleId }
                )
                .Join(
                    _appDbContext.Roles.AsNoTracking().Where(role => role.Name == ApplicationUserRoles.Admin),
                    userRole => userRole.RoleId,
                    role => role.Id,
                    (userRole, role) => userRole.Id
                )
                .Distinct()
                .CountAsync(ct);
        }

        public async Task<UserAccountStatisticsDto> GetUserAccountStatisticsAsync(CancellationToken ct)
        {
            var statistics = await _appDbContext.Users
                .AsNoTracking()
                .GroupBy(_ => 1)
                .Select(users => new UserAccountStatisticsDto(
                    users.LongCount(),
                    users.LongCount(user => user.IsActive),
                    users.LongCount(user => !user.IsActive)))
                .SingleOrDefaultAsync(ct);

            return statistics ?? new UserAccountStatisticsDto(0, 0, 0);
        }

        public async Task<PagedResponse<UserDetailsDto>> GetAllUsersAsync(
            string? search,
            bool? isActive,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            search = search?.Trim();

            var query = _appDbContext.Users
                .AsNoTracking();

            if (isActive.HasValue) {
                query = query.Where(u => u.IsActive == isActive.Value);
            }

            query = ApplyNormalizedUserSearch(query, search);

            var totalCount = await query.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await query
                .OrderByDescending(u => u.IsActive)
                .ThenByDescending(u => u.UpdatedAt)
                .ThenBy(u => u.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new UserDetailsDto(
                    UserId: u.Id,
                    Email: u.Email,
                    UserName: u.UserName,
                    DisplayName: u.DisplayName,
                    CreatedAt: u.CreatedAt,
                    UpdatedAt: u.UpdatedAt,
                    DeactivatedAt: u.DeactivatedAt,
                    IsActive: u.IsActive
                ))
                .ToListAsync(ct);

            items = await AddUserProjectCountsAsync(items, ct);

            return new PagedResponse<UserDetailsDto>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages
            );
        }

        public async Task<UserDetailsDto> GetUserDetailsAsync(string userId, CancellationToken ct)
        {
            var user = await _appDbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new UserDetailsDto(
                    UserId: u.Id,
                    Email: u.Email,
                    UserName: u.UserName,
                    DisplayName: u.DisplayName,
                    CreatedAt: u.CreatedAt,
                    UpdatedAt: u.UpdatedAt,
                    DeactivatedAt: u.DeactivatedAt,
                    IsActive: u.IsActive
                ))
                .FirstOrDefaultAsync(ct);

            if (user is null)
                throw new NotFoundException("User not found.");

            return (await AddUserProjectCountsAsync(new[] { user }, ct)).Single();
        }

        public async Task<PagedResponse<UserLookupDto>> GetUserLookupAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            search = search?.Trim();

            var query = _appDbContext.Users
                .AsNoTracking()
                .Where(u => u.IsActive);

            query = ApplyNormalizedUserSearch(query, search);

            var totalCount = await query.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await query
                .OrderBy(u => u.DisplayName ?? u.UserName)
                .ThenBy(u => u.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new UserLookupDto(
                    u.Id,
                    u.DisplayName,
                    u.Email))
                .ToListAsync(ct);

            return new PagedResponse<UserLookupDto>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<bool> DeactivateUserAsync(string userId, CancellationToken ct)
        {
            try {
                if (_appDbContext.Database.IsRelational())
                    return await DeactivateUserInTransactionAsync(userId, ct);

                var accountDeactivated = await DeactivateUserCoreAsync(userId, ct);
                await RevokeActiveRefreshTokensAsync(userId, ct);
                await RevokeActiveProjectMembershipsAsync(userId, ct);
                return accountDeactivated;
            } catch (DbUpdateException ex) when (IsSerializationFailure(ex.InnerException)) {
                throw new ConcurrencyException("User deactivation was interrupted by another concurrent request.");
            } catch (PostgresException ex) when (IsSerializationFailure(ex)) {
                throw new ConcurrencyException("User deactivation was interrupted by another concurrent request.");
            }
        }

        public async Task<bool> ReactivateUserAsync(string userId, CancellationToken ct)
        {
            try {
                var operationStamp = Guid.NewGuid().ToString();
                if (_appDbContext.Database.IsRelational())
                    return await ReactivateUserInTransactionAsync(userId, operationStamp, ct);

                return await ReactivateUserCoreAsync(userId, operationStamp, ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("User was modified by another request.");
            }
        }

        private static IQueryable<ApplicationUser> ApplyNormalizedUserSearch(
            IQueryable<ApplicationUser> query,
            string? search)
        {
            if (string.IsNullOrWhiteSpace(search))
                return query;

            var terms = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var term in terms) {
                var normalizedTerm = UserSearchNormalizer.Normalize(term);
                query = query.Where(user =>
                    (user.NormalizedUserName != null && user.NormalizedUserName.Contains(normalizedTerm)) ||
                    (user.NormalizedEmail != null && user.NormalizedEmail.Contains(normalizedTerm)) ||
                    (user.DisplayName != null && user.DisplayName.ToUpper().Contains(normalizedTerm)));
            }

            return query;
        }

        private Task<bool> ReactivateUserInTransactionAsync(string userId, string operationStamp, CancellationToken ct)
        {
            var strategy = _appDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;

            // Reactivate the account after clearing any rolled-back attempt.
            Task<bool> ReactivateAccountAsync(string targetUserId, CancellationToken transactionCt)
            {
                // Discard changes from a rolled-back attempt before retrying.
                if (attempt++ > 0)
                    _appDbContext.ChangeTracker.Clear();
                return ReactivateUserCoreAsync(targetUserId, operationStamp, transactionCt);
            }

            // Confirm this request's active account stamp after an uncertain commit.
            Task<bool> VerifyCommitAsync(string targetUserId, CancellationToken verificationCt)
                => _appDbContext.Users.AsNoTracking().AnyAsync(user =>
                    user.Id == targetUserId && user.ConcurrencyStamp == operationStamp && user.IsActive,
                    verificationCt);

            return ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                strategy: strategy,
                state: userId,
                operation: ReactivateAccountAsync,
                verifySucceeded: VerifyCommitAsync,
                beginTransaction: (context, transactionCt) => context.Database.BeginTransactionAsync(transactionCt),
                cancellationToken: ct);
        }

        private async Task<bool> ReactivateUserCoreAsync(string userId, string operationStamp, CancellationToken ct)
        {
            var user = await _appDbContext.Users
                .Where(u => u.Id == userId)
                .FirstOrDefaultAsync(ct);

            if (user is null)
                throw new NotFoundException("User not found.");

            if (user.IsActive)
                return false;

            user.Reactivate();
            UserAccountActivity.Record(_appDbContext, ActivityEventType.UserAccountActivated, userId, _currentUser.UserId,
                [new(ActivityFieldNames.Common.IsActive, "False", "True")]);
            // Reject a competing save that read the same inactive account.
            user.ConcurrencyStamp = operationStamp;

            await _appDbContext.SaveChangesAsync(ct);
            return true;
        }

        private Task<bool> DeactivateUserInTransactionAsync(string userId, CancellationToken ct)
        {
            var executionStrategy = _appDbContext.Database.CreateExecutionStrategy();
            var operationStamp = Guid.NewGuid().ToString();

            if (_kanbanDbContext.Database.IsRelational()) {
                var sharedConnection = _appDbContext.Database.GetDbConnection();
                _kanbanDbContext.Database.SetDbConnection(sharedConnection);
            }

            // Confirm this request's inactive account stamp after an uncertain commit.
            Task<bool> VerifyCommit(string targetUserId, CancellationToken verificationCt)
                => _appDbContext.Users.AsNoTracking().AnyAsync(
                    user => user.Id == targetUserId &&
                        user.ConcurrencyStamp == operationStamp &&
                        !user.IsActive,
                    verificationCt);

            return ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                strategy: executionStrategy,
                state: userId,
                operation: (targetUserId, transactionCt) =>
                    ExecuteDeactivationAttemptAsync(targetUserId, operationStamp, transactionCt),
                verifySucceeded: VerifyCommit,
                // Serialize deactivation with the safeguards checked within the transaction.
                beginTransaction: (context, transactionCt) =>
                    context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                cancellationToken: ct);
        }

        private async Task<bool> ExecuteDeactivationAttemptAsync(
            string userId, string operationStamp, CancellationToken ct)
        {
            _appDbContext.ChangeTracker.Clear();
            _kanbanDbContext.ChangeTracker.Clear();

            if (_kanbanDbContext.Database.IsRelational()) {
                // Include membership changes in the account-deactivation transaction.
                var accountTransaction = _appDbContext.Database.CurrentTransaction!;
                var sharedTransaction = accountTransaction.GetDbTransaction();
                await _kanbanDbContext.Database.UseTransactionAsync(sharedTransaction, ct);
            }

            try {
                var persistedChange = await DeactivateUserCoreAsync(userId, ct);
                await RevokeActiveRefreshTokensAsync(userId, ct);
                await RevokeActiveProjectMembershipsAsync(userId, ct);

                // Only an account transition owns new verification evidence.
                // An already-inactive request must preserve an earlier request's stamp
                // Its idempotent cleanup can be retried if commit is uncertain.
                if (persistedChange) {
                    var user = _appDbContext.Users.Local.Single(u => u.Id == userId);
                    user.ConcurrencyStamp = operationStamp;
                    await _appDbContext.SaveChangesAsync(ct);
                }
                return persistedChange;
            } finally {
                if (_kanbanDbContext.Database.IsRelational())
                    await _kanbanDbContext.Database.UseTransactionAsync(null, ct);
            }
        }

        private async Task<bool> DeactivateUserCoreAsync(string userId, CancellationToken ct)
        {
            var user = await _appDbContext.Users
                .Where(u => u.Id == userId)
                .FirstOrDefaultAsync(ct);

            if (user is null)
                throw new NotFoundException("User not found.");

            if (!user.IsActive)
                return false;

            var activeOwnedProjectNames = await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(project => project.OwnerUserId == userId && project.IsActive)
                .Select(project => project.Name)
                .ToListAsync(ct);

            if (activeOwnedProjectNames.Count > 0) {
                var projectNames = string.Join(
                    Environment.NewLine,
                    activeOwnedProjectNames.Select(FormatProjectNameForConflictMessage));
                throw new ConflictException(
                    $"Cannot deactivate user because they own active projects. Transfer ownership first for:{Environment.NewLine}{projectNames}");
            }

            var isAdmin = await IsAdminAsync(userId, ct);
            if (isAdmin) {
                var activeAdminCount = await CountActiveAdminsAsync(ct);
                if (activeAdminCount <= 1)
                    throw new InvalidOperationException("Cannot deactivate the last active admin.");
            }

            user.Deactivate();
            UserAccountActivity.Record(_appDbContext, ActivityEventType.UserAccountDeactivated, userId, _currentUser.UserId,
                [new(ActivityFieldNames.Common.IsActive, "True", "False")]);

            await _appDbContext.SaveChangesAsync(ct);
            return true;
        }

        private static string FormatProjectNameForConflictMessage(string projectName)
            => projectName
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();

        private async Task RevokeActiveRefreshTokensAsync(string userId, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var refreshTokens = await _appDbContext.RefreshTokens
                .Where(token =>
                    token.UserId == userId &&
                    token.RevokedAt == null &&
                    token.ExpiresAt > now)
                .ToListAsync(ct);

            if (refreshTokens.Count == 0)
                return;

            foreach (var refreshToken in refreshTokens) {
                refreshToken.RevokedAt = now;
            }

            await _appDbContext.SaveChangesAsync(ct);
        }

        private async Task RevokeActiveProjectMembershipsAsync(string userId, CancellationToken ct)
        {
            var memberships = await _kanbanDbContext.ProjectMembers
                .Where(pm => pm.UserId == userId && pm.IsActive)
                .Join(
                    _kanbanDbContext.Projects.Where(p => p.IsActive && p.OwnerUserId != userId),
                    pm => pm.ProjectId,
                    p => p.Id,
                    (pm, _) => pm)
                .ToListAsync(ct);

            if (memberships.Count == 0)
                return;

            foreach (var membership in memberships) {
                membership.Leave();
            }

            await _kanbanDbContext.SaveChangesAsync(ct);
        }

        private async Task<List<UserDetailsDto>> AddUserProjectCountsAsync(
            IEnumerable<UserDetailsDto> users,
            CancellationToken ct)
        {
            var userList = users.ToList();
            if (userList.Count == 0)
                return userList;

            var userIds = userList.Select(u => u.UserId).ToHashSet();

            var ownedCounts = await _kanbanDbContext.Projects
                .AsNoTracking()
                .Where(p => userIds.Contains(p.OwnerUserId))
                .GroupBy(p => p.OwnerUserId)
                .Select(g => new
                {
                    UserId = g.Key,
                    Active = g.Count(p => p.IsActive),
                    Inactive = g.Count(p => !p.IsActive)
                })
                .ToDictionaryAsync(x => x.UserId, x => x, ct);

            var membershipCounts = await _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .Join(
                    _kanbanDbContext.Projects.AsNoTracking(),
                    member => member.ProjectId,
                    project => project.Id,
                    (member, project) => new { member, project })
                .Where(x =>
                    userIds.Contains(x.member.UserId) &&
                    x.project.OwnerUserId != x.member.UserId)
                .GroupBy(x => x.member.UserId)
                .Select(g => new
                {
                    UserId = g.Key,
                    Active = g.Count(x => x.member.IsActive),
                    Inactive = g.Count(x => !x.member.IsActive),
                    DeactivatedProjects = g
                        .Where(x => !x.project.IsActive)
                        .Select(x => x.project.Id)
                        .Distinct()
                        .Count()
                })
                .ToDictionaryAsync(x => x.UserId, x => x, ct);

            return userList
                .Select(user =>
                {
                    ownedCounts.TryGetValue(user.UserId, out var owned);
                    membershipCounts.TryGetValue(user.UserId, out var memberships);

                    var activeOwned = owned?.Active ?? 0;
                    var inactiveOwned = owned?.Inactive ?? 0;
                    var inactiveMembershipProjects = memberships?.DeactivatedProjects ?? 0;

                    return user with
                    {
                        ActiveOwnedProjectCount = activeOwned,
                        InactiveOwnedProjectCount = inactiveOwned,
                        OwnedProjectCount = activeOwned + inactiveOwned,
                        ActiveMembershipCount = memberships?.Active ?? 0,
                        InactiveMembershipCount = memberships?.Inactive ?? 0,
                        DeactivatedProjectsCount = inactiveOwned + inactiveMembershipProjects
                    };
                })
                .ToList();
        }

        private static bool IsSerializationFailure(Exception? ex)
            => ex is PostgresException postgresException &&
               postgresException.SqlState == PostgresErrorCodes.SerializationFailure;
    }
}
