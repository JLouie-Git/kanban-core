using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.ProjectMembers.Reactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class ReactivateProjectMemberHandlerTests
    {
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectAccessService> _projectAccessService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly ReactivateProjectMemberHandler _handler;

        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";

        public ReactivateProjectMemberHandlerTests()
        {
            _userService = new Mock<IUserService>();
            _projectAccessService = new Mock<IProjectAccessService>();
            _projectRepository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new ReactivateProjectMemberHandler(
                _userService.Object,
                _projectRepository.Object,
                _projectMemberRepository.Object,
                _projectAccessService.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateInactiveMember_WhenUserIsEligible()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Constants.MaxProjects - 1);
            _projectMemberRepository.Setup(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .Callback<Project, string, int, CancellationToken>((p, userId, _, _) => p.RejoinMember(userId))
                .ReturnsAsync(true);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeTrue();
            _projectMemberRepository.Verify(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, Constants.MaxProjects, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenUserIsNotAMember()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not a member*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenMemberIsAlreadyActive()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*already a member*");
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateInactiveMember_WhenTargetUserIsAdmin()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, true));
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Constants.MaxProjects - 1);
            _projectMemberRepository.Setup(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .Callback<Project, string, int, CancellationToken>((p, userId, _, _) => p.RejoinMember(userId))
                .ReturnsAsync(true);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeTrue();
            _projectMemberRepository.Verify(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, Constants.MaxProjects, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _userService.Verify(x => x.GetUserStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetJoinedProjectCountsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserReachedProjectLimit()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Constants.MaxProjects);

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*maximum number of projects*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenAtomicLimitCheckFails()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Constants.MaxProjects - 1);
            _projectMemberRepository.Setup(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*maximum number of projects*");

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeFalse();
        }

        private static Project CreateOwnedProject()
            => new("Project", "Description", OwnerId);
    }
}
