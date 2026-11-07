using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class TransferProjectOwnerHandlerTests
    {
        private const string OwnerId = "owner-user";
        private const string TargetUserId = "target-user";

        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly TransferProjectOwnerHandler _handler;

        public TransferProjectOwnerHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _userService = new Mock<IUserService>();
            _currentUser = new Mock<ICurrentUser>();
            _projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    It.IsAny<Project>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((project, newOwnerId, transferAsAdmin, _, recordActivity, activityId) =>
                {
                    if (transferAsAdmin)
                        project.TransferOwnershipAsAdmin(newOwnerId);
                    else
                        project.TransferOwnership(newOwnerId);
                })
                .Returns(Task.CompletedTask);

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);
            _handler = new TransferProjectOwnerHandler(
                _repository.Object,
                _projectMemberRepository.Object,
                _userService.Object,
                _currentUser.Object, Mock.Of<ISecurityEventWriter>(), Mock.Of<IActivityRecorder>());
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenCurrentUserOwnsActiveProjectAndTargetIsActiveMember()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest($" {TargetUserId} "),
                CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.Members.Single(m => m.UserId == TargetUserId).ProjectRole.Should().Be(ProjectRoles.Owner);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                false,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenTransferWouldExceedActiveProjectLimit()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    TargetUserId,
                    false,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((transferProject, newOwnerId, _, _, recordActivity, activityId) =>
                    transferProject.TransferOwnership(newOwnerId, deactivateDemotedOwners: true))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);

            project.OwnerUserId.Should().Be(TargetUserId);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                false,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenCurrentUserDoesNotOwnProject()
        {
            var projectId = Guid.NewGuid();

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = () => _handler.HandleAsync(
                projectId,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Project not found.");
            _userService.Verify(x => x.GetUserStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);
            project.Deactivate();

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);
            var newOwner = project.Members.Single(m => m.UserId == TargetUserId);

            project.IsActive.Should().BeFalse();
            project.OwnerUserId.Should().Be(TargetUserId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                false,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenInactiveProjectTransferWouldExceedActiveProjectLimit()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);
            project.Deactivate();

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    TargetUserId,
                    false,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((transferProject, newOwnerId, _, _, recordActivity, activityId) =>
                    transferProject.TransferOwnership(newOwnerId, deactivateDemotedOwners: true))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);
            var newOwner = project.Members.Single(m => m.UserId == TargetUserId);

            project.IsActive.Should().BeFalse();
            project.OwnerUserId.Should().Be(TargetUserId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                false,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenInactiveProjectTargetMembershipIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);
            project.Deactivate();

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            var newOwner = project.Members.Single(m => m.UserId == TargetUserId);

            project.IsActive.Should().BeFalse();
            project.OwnerUserId.Should().Be(TargetUserId);
            newOwner.ProjectRole.Should().Be(ProjectRoles.Owner);
            newOwner.IsActive.Should().BeTrue();
            newOwner.LeftAt.Should().BeNull();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                false,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenTargetUserDoesNotExist()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ExistingUserStatusDto?)null);

            var act = () => _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("User not found.");
            project.OwnerUserId.Should().Be(OwnerId);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectActiveUserWhoIsNotAProjectMember()
        {
            var project = new Project("Project", "Description", OwnerId);
            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            var securityEvents = new Mock<ISecurityEventWriter>();
            var handler = new TransferProjectOwnerHandler(
                _repository.Object,
                _projectMemberRepository.Object,
                _userService.Object,
                _currentUser.Object,
                securityEvents.Object, Mock.Of<IActivityRecorder>());

            var act = () => handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Member not found in this project.");
            project.OwnerUserId.Should().Be(OwnerId);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                It.IsAny<Project>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Never);
            securityEvents.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, false, false));

            var act = () => _handler.HandleAsync(
                project.Id,
                new TransferProjectOwnerRequest(TargetUserId),
                CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Target user is inactive.");
            project.OwnerUserId.Should().Be(OwnerId);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
