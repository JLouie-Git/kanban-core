using KanbanCore.Application.Common.Validations;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.Remove
{
    public sealed class RemoveProjectMemberHandler
    {
        private readonly IProjectAccessService _projectAccessService;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public RemoveProjectMemberHandler(
            IProjectAccessService projectAccessService,
            IProjectRepository projectRepository,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _projectAccessService = projectAccessService;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(Guid projectId, string memberId, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            ValidationHelper.EnsureIdProvided(projectId, nameof(projectId), "Project");

            if (string.IsNullOrWhiteSpace(memberId))
                throw new ArgumentException("Member Id is required.", nameof(memberId));

            var activityId = Guid.NewGuid();

            // Reload authorization and membership state on each transaction attempt.
            async Task<Project> RemoveMemberWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _projectAccessService
                    .GetActiveOwnedProjectWithMembersAsync(projectId, requestor, transactionCt);

                if (project.OwnerUserId == memberId)
                    throw new InvalidOperationException("Project owner cannot be removed as a member.");

                var member = project.Members.FirstOrDefault(m => m.UserId == memberId)
                    ?? throw new InvalidOperationException("User is not a member of this project.");

                if (!member.IsActive)
                    return project;

                // Whether member account is active or inactive
                // member access to a project can be removed
                project.RemoveMember(memberId);
                _activityRecorder.Record(MembershipActivity.Create(
                    project, memberId, ActivityEventType.MembershipRemoved, requestor, activityId));
                await _projectRepository.SaveChangesAsync(transactionCt);
                return project;
            }

            // Verify this request's history after an uncertain commit.
            Task<bool> VerifyRemovalCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            await _unitOfWork.ExecuteAsync(
                operation: RemoveMemberWithActivityAsync,
                verifySucceeded: VerifyRemovalCommittedAsync,
                ct: ct);
        }
    }
}
