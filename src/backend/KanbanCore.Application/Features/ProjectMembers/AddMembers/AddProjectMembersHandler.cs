using KanbanCore.Application.Features.Projects.Common;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.ProjectMembers.AddMembers
{
    public sealed class AddProjectMembersHandler
    {
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly IProjectAccessService _projectAccessService;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;

        public AddProjectMembersHandler(
            IProjectMemberRepository projectMemberRepository,
            IProjectRepository projectRepository,
            IProjectAccessService projectAccessService,
            IUserService userService,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder)
        {
            _projectMemberRepository = projectMemberRepository;
            _projectRepository = projectRepository;
            _projectAccessService = projectAccessService;
            _userService = userService;
            _currentUser = currentUser;
            _activityRecorder = activityRecorder;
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
                    id != project.OwnerUserId &&
                    !activeMemberUserIds.Contains(id) &&
                    !inactiveFormerMemberUserIds.Contains(id))
                .ToList();

            var usersAtProjectLimit = await _projectMemberRepository
                .GetUserIdsAtProjectLimitAsync(candidateMemberUserIds, ct);

            var statuses = new Dictionary<string, AddProjectMemberStatus>();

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

                if (activeMemberUserIds.Contains(id)) {
                    statuses[id] = AddProjectMemberStatus.AlreadyMember;
                    continue;
                }

                if (inactiveFormerMemberUserIds.Contains(id)) {
                    statuses[id] = AddProjectMemberStatus.ReactivateRequired;
                    continue;
                }

                if (usersAtProjectLimit.Contains(id)) {
                    statuses[id] = AddProjectMemberStatus.ProjectLimitReached;
                    continue;
                }

                statuses[id] = await TryAddMemberAsync(project, projectId, requestor, id, ct);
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

        private async Task<AddProjectMemberStatus> TryAddMemberAsync(
            Project project,
            Guid projectId,
            string requestor,
            string memberId,
            CancellationToken ct)
        {
            try
            {
                var activityId = Guid.NewGuid();

                var added = await _projectMemberRepository.AddMemberIfWithinProjectLimitAsync(
                    project,
                    memberId,
                    ct,
                    recordActivity: currentProject =>
                    {
                        var activity = MembershipActivity.Create(
                            currentProject,
                            memberId,
                            ActivityEventType.MembershipAdded,
                            requestor,
                            activityId);

                        _activityRecorder.Record(activity);
                    },
                    activityId: activityId);

                return added
                    ? AddProjectMemberStatus.Added
                    : AddProjectMemberStatus.ProjectLimitReached;
            }
            catch (ConflictException)
            {
                var latestProject = await _projectRepository
                    .GetByIdForOwnedProjectWithMembersNoTrackingAsync(projectId, requestor, ct);

                ProjectAccessChecks.EnsureProjectExists(latestProject);

                var latestActiveMemberUserIds = latestProject.Members
                    .Where(m => m.IsActive)
                    .Select(m => m.UserId)
                    .ToHashSet();

                return latestActiveMemberUserIds.Contains(memberId)
                    ? AddProjectMemberStatus.AlreadyMember
                    : AddProjectMemberStatus.Conflict;
            }
        }
    }
}
