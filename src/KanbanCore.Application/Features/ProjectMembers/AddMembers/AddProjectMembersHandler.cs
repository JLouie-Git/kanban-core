using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Persistence;
using System.Security.Cryptography;

namespace KanbanCore.Application.Features.ProjectMembers.AddMembers
{
    public sealed class AddProjectMembersHandler
    {
        private readonly IProjectMemberRepository _projectMemberRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;
       
        public AddProjectMembersHandler(IProjectMemberRepository projectMemberRepository, IProjectRepository projectRepository, IUserService userService, ICurrentUser currentUser)
        {
            _projectMemberRepository = projectMemberRepository;
            _projectRepository = projectRepository;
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

            var project = await _projectRepository.GetByIdForOwnedProjectWithMembersAsync(projectId, requestor, ct);
            if (project is null)
                throw new NotFoundException("Project not found.");

            if (!project.IsActive)
                throw new InvalidOperationException("Cannot modify an inactive project.");

            var users = await _userService.GetExistingUsersStatusAsync(requestedIds, ct);
            var activeExistingUserIds = users
                .Where(u => u.IsActive)
                .Select(u => u.UserId)
                .ToList();

            var activeMemberUserIds = project.Members
                .Where(m => m.IsActive)
                .Select(m => m.UserId)
                .ToHashSet();

            var candidateMemberUserIds = activeExistingUserIds
                .Where(id => !activeMemberUserIds.Contains(id))
                .ToList();

            var joinedProjectCounts = await _projectMemberRepository
                .GetJoinedProjectCountsAsync(candidateMemberUserIds, ct);

            var statuses = new Dictionary<string, AddProjectMemberStatus>();
            var hasChanges = false;
            foreach (var candidateMemberUserId in candidateMemberUserIds)
            {
                if (candidateMemberUserId == project.OwnerUserId) 
                {
                    statuses[candidateMemberUserId] = AddProjectMemberStatus.CannotAddOwner;
                    continue;
                }

                var numberOfProjects = joinedProjectCounts.GetValueOrDefault(candidateMemberUserId);
                if (numberOfProjects >= Constants.MaxProjects) 
                {
                    statuses[candidateMemberUserId] = AddProjectMemberStatus.ProjectLimitReached;
                    continue;
                }

                project.AddMember(candidateMemberUserId);
                statuses[candidateMemberUserId] = AddProjectMemberStatus.Added; 
                hasChanges = true;
            }

            if (hasChanges)
                await _projectRepository.SaveChangesAsync(ct);

            var inactiveUsers = users
                .Where(u => !u.IsActive)
                .Select(u => u.UserId);

            foreach (var inactiveUser in inactiveUsers)
                statuses[inactiveUser] = AddProjectMemberStatus.Inactive;

            var foundUserIds = users.Select(u => u.UserId).ToHashSet();
            var notFoundUsers = requestedIds
                .Where(id => !foundUserIds.Contains(id));

            foreach (var notFoundUser in notFoundUsers)
                statuses[notFoundUser] = AddProjectMemberStatus.NotFound;

            var alreadyMembers = activeExistingUserIds
                .Where(id => !candidateMemberUserIds.Contains(id));

            foreach (var alreadyMember in alreadyMembers)
                statuses[alreadyMember] = AddProjectMemberStatus.AlreadyMember;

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
