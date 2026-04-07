using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.AddMembers
{
    public sealed class AddProjectMembersHandler
    {
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectAccessService _projectAccessService;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;
       
        public AddProjectMembersHandler(IProjectMemberRepository projectMemberRepository, IProjectRepository projectRepository, IProjectAccessService projectAccessService, IUserService userService, ICurrentUser currentUser)
        {
            _projectMemberRepository = projectMemberRepository;
            _projectRepository = projectRepository;
            _projectAccessService = projectAccessService;
            _userService = userService;
            _currentUser = currentUser;
        }

        public async Task<AddProjectMembersResponse> HandleAsync(Guid projectId, AddProjectMembersRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            if (request.UserIds is null || request.UserIds.Count == 0)
                throw new ArgumentException("At least one user ID is required.", nameof(request.UserIds));

            var requestedIds = request.UserIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();

            if (requestedIds.Count == 0)
                throw new ArgumentException("At least one valid user ID is required.", nameof(request.UserIds));

            var project = await _projectAccessService
                .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, ct);

            var users = await _userService.GetExistingUsersStatusAsync(requestedIds, ct);
            var userStatusMap = users.ToDictionary(u => u.UserId);

            var activeMemberUserIds = project.Members
                .Where(m => m.IsActive)
                .Select(m => m.UserId)
                .ToHashSet();

            var inactiveFormerMemberUserIds = project.Members
                .Where(m => !m.IsActive)
                .Select(m => m.UserId)
                .ToHashSet();

            var candidateMemberUserIds = requestedIds
                .Where(id =>
                    userStatusMap.TryGetValue(id, out var user) &&
                    user.IsActive &&
                    !user.IsAdmin &&
                    id != project.OwnerUserId &&
                    !activeMemberUserIds.Contains(id) &&
                    !inactiveFormerMemberUserIds.Contains(id))
                .ToList();

            var joinedProjectCounts = await _projectMemberRepository
                .GetJoinedProjectCountsAsync(candidateMemberUserIds, ct);

            var statuses = new Dictionary<string, AddProjectMemberStatus>();
            var pendingAdds = new List<string>();

            foreach (var id in requestedIds)
            {
                if (!userStatusMap.TryGetValue(id, out var user)) {
                    statuses[id] = AddProjectMemberStatus.NotFound;
                    continue;
                }

                if (!user.IsActive) {
                    statuses[id] = AddProjectMemberStatus.Inactive;
                    continue;
                }

                if (id == project.OwnerUserId) {
                    statuses[id] = AddProjectMemberStatus.CannotAddOwner;
                    continue;
                }

                if (user.IsAdmin) {
                    statuses[id] = AddProjectMemberStatus.AdminNotAllowed;
                    continue;
                }

                if (activeMemberUserIds.Contains(id)) {
                    statuses[id] = AddProjectMemberStatus.AlreadyMember;
                    continue;
                }

                if (inactiveFormerMemberUserIds.Contains(id)) {
                    statuses[id] = AddProjectMemberStatus.ReactivateRequired;
                    continue;
                }

                var numberOfProjects = joinedProjectCounts.GetValueOrDefault(id);
                if (numberOfProjects >= Constants.MaxProjects) {
                    statuses[id] = AddProjectMemberStatus.ProjectLimitReached;
                    continue;
                }

                project.AddMember(id);
                pendingAdds.Add(id);
            }

            if (pendingAdds.Count > 0) {
                try {
                    await _projectRepository.SaveChangesAsync(ct);

                    foreach (var id in pendingAdds)
                        statuses[id] = AddProjectMemberStatus.Added;
                } catch (ConflictException) {
                    var latestProject = await _projectRepository
                        .GetByIdForOwnedProjectWithMembersNoTrackingAsync(projectId, requestor, ct);

                    if (latestProject is null)
                        throw new NotFoundException("Project not found.");

                    var latestActiveMemberUserIds = latestProject.Members
                        .Where(m => m.IsActive)
                        .Select(m => m.UserId)
                        .ToHashSet();

                    foreach (var id in pendingAdds)
                    {
                        statuses[id] = latestActiveMemberUserIds.Contains(id)
                            ? AddProjectMemberStatus.AlreadyMember
                            : AddProjectMemberStatus.Conflict;
                    }
                }
            }

            var result = requestedIds
                .Select(id => new AddProjectMemberResult(
                    id,
                    statuses.TryGetValue(id, out var status)
                        ? status
                        : AddProjectMemberStatus.Invalid))
                .ToList();

            return new AddProjectMembersResponse(result);
        }
    }
}
