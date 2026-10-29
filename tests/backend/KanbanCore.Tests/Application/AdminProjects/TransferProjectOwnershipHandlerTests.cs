using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Projects.Transfer;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class TransferProjectOwnershipHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private const string OwnerId = "owner-user";
        private const string TargetUserId = "target-user";

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly TransferProjectOwnershipHandler _handler;

        public TransferProjectOwnershipHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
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

            _handler = new TransferProjectOwnershipHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object,
                _projectMemberRepository.Object, Mock.Of<ISecurityEventWriter>(), Mock.Of<IActivityRecorder>());
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenTargetUserIsEligible()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.Members.Single(m => m.UserId == TargetUserId).ProjectRole.Should().Be(ProjectRoles.Owner);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeTrue();
            previousOwner.LeftAt.Should().BeNull();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenTransferWouldExceedActiveProjectLimit()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    TargetUserId,
                    true,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((transferProject, newOwnerId, _, _, recordActivity, activityId) =>
                    transferProject.TransferOwnershipAsAdmin(newOwnerId, deactivateDemotedOwners: true))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);

            project.OwnerUserId.Should().Be(TargetUserId);
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenTargetUserIsActiveNonMember()
        {
            var project = new Project("Project", "Description", OwnerId);
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var targetMember = project.Members.Single(m => m.UserId == TargetUserId);

            project.OwnerUserId.Should().Be(TargetUserId);
            targetMember.IsActive.Should().BeTrue();
            targetMember.ProjectRole.Should().Be(ProjectRoles.Owner);
            project.Members.Single(m => m.UserId == OwnerId).ProjectRole.Should().Be(ProjectRoles.Member);
            project.Members.Single(m => m.UserId == OwnerId).IsActive.Should().BeTrue();
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenCurrentOwnerMembershipIsInactive()
        {
            var project = CreateProjectWithTargetMember();
            project.Members.Single(m => m.UserId == OwnerId).Leave();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);

            project.OwnerUserId.Should().Be(TargetUserId);
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            project.Members.Single(m => m.UserId == TargetUserId).ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenProjectIsInactive()
        {
            var project = CreateProjectWithTargetMember();
            project.Deactivate();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);
            var targetMember = project.Members.Single(m => m.UserId == TargetUserId);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.IsActive.Should().BeFalse();
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            targetMember.IsActive.Should().BeTrue();
            targetMember.ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivatePreviousOwner_WhenInactiveProjectTransferWouldExceedActiveProjectLimit()
        {
            var project = CreateProjectWithTargetMember();
            project.Deactivate();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    TargetUserId,
                    true,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((transferProject, newOwnerId, _, _, recordActivity, activityId) =>
                    transferProject.TransferOwnershipAsAdmin(newOwnerId, deactivateDemotedOwners: true))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var previousOwner = project.Members.Single(m => m.UserId == OwnerId);
            var targetMember = project.Members.Single(m => m.UserId == TargetUserId);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.IsActive.Should().BeFalse();
            previousOwner.IsActive.Should().BeFalse();
            previousOwner.LeftAt.Should().NotBeNull();
            previousOwner.ProjectRole.Should().Be(ProjectRoles.Member);
            targetMember.IsActive.Should().BeTrue();
            targetMember.ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenCurrentOwnerUserIsInactive()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _userService.Setup(x => x.GetUserStatusAsync(OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(OwnerId, false, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.Members.Single(m => m.UserId == OwnerId).ProjectRole.Should().Be(ProjectRoles.Member);
            project.Members.Single(m => m.UserId == TargetUserId).ProjectRole.Should().Be(ProjectRoles.Owner);
            _userService.Verify(x => x.GetUserStatusAsync(OwnerId, It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateTargetMember_WhenTargetMembershipIsInactive()
        {
            var project = CreateProjectWithTargetMember();
            project.Members.Single(m => m.UserId == TargetUserId).Leave();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            var targetMember = project.Members.Single(m => m.UserId == TargetUserId);

            project.OwnerUserId.Should().Be(TargetUserId);
            targetMember.IsActive.Should().BeTrue();
            targetMember.LeftAt.Should().BeNull();
            targetMember.ProjectRole.Should().Be(ProjectRoles.Owner);
            project.Members.Single(m => m.UserId == OwnerId).ProjectRole.Should().Be(ProjectRoles.Member);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserDoesNotExist()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ExistingUserStatusDto?)null);

            var act = () => _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("User not found.");
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserIsInactive()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, false, false));

            var act = () => _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Target user is inactive.");
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserIsCurrentOwner()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(OwnerId, true, false));

            var act = () => _handler.HandleAsync(project.Id, OwnerId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Target user is already the project owner.");
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldTransferOwnership_WhenTargetUserIsAdmin()
        {
            var project = CreateProjectWithTargetMember();
            _projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, true));

            await _handler.HandleAsync(project.Id, TargetUserId, CancellationToken.None);

            project.OwnerUserId.Should().Be(TargetUserId);
            project.Members.Single(m => m.UserId == TargetUserId).ProjectRole.Should().Be(ProjectRoles.Owner);
            _projectMemberRepository.Verify(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                project,
                TargetUserId,
                true,
                It.IsAny<CancellationToken>(),
                It.IsAny<Action<Project, string>>(),
                It.IsAny<Guid?>()), Times.Once);
        }

        private static Project CreateProjectWithTargetMember()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(TargetUserId);

            return project;
        }
    }
}
