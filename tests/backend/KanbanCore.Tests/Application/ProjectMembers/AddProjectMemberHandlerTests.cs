using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class AddProjectMemberHandlerTests
    {
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectAccessService> _projectAccessService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly AddProjectMemberHandler _handler;

        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";

        public AddProjectMemberHandlerTests()
        {
            _userService = new Mock<IUserService>();
            _projectAccessService = new Mock<IProjectAccessService>();
            _projectRepository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new AddProjectMemberHandler(
                _userService.Object,
                _projectRepository.Object,
                _projectMemberRepository.Object,
                _projectAccessService.Object,
                _currentUser.Object, Mock.Of<IActivityRecorder>());
        }

        [Fact]
        public async Task HandleAsync_ShouldAddNewMember_WhenUserIsEligible()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, string, CancellationToken, Action<Project>, Guid?>((p, userId, _, record, _) => { p.AddMember(userId); record(p); })
                .ReturnsAsync(true);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Should().Contain(x => x.UserId == MemberId && x.IsActive);
            _projectMemberRepository.Verify(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenUserIsAnInactiveFormerMember()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*reactivate member endpoint*");

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeFalse();
            _projectMemberRepository.Verify(x => x.HasReachedProjectLimitAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenAtomicLimitCheckFails()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*maximum number of projects*");

            project.Members.Should().NotContain(x => x.UserId == MemberId);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenUserIsAlreadyAnActiveMember()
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

            _projectMemberRepository.Verify(x => x.HasReachedProjectLimitAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserIsInactive()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, false, false));

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*inactive*");

            _projectMemberRepository.Verify(x => x.HasReachedProjectLimitAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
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
            _projectMemberRepository.Verify(x => x.HasReachedProjectLimitAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldAddMember_WhenTargetUserIsAdmin()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, true));
            _projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, string, CancellationToken, Action<Project>, Guid?>((p, userId, _, record, _) => { p.AddMember(userId); record(p); })
                .ReturnsAsync(true);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Should().Contain(x => x.UserId == MemberId && x.IsActive);
            _projectMemberRepository.Verify(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetUserReachedProjectLimit()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            _projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*maximum number of projects*");

            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotOwnedByRequestor()
        {
            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(It.IsAny<Guid>(), OwnerId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NotFoundException("Project not found."));

            var act = () => _handler.HandleAsync(Guid.NewGuid(), MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");
        }

        private static Project CreateOwnedProject()
            => new("Project", "Description", OwnerId);
    }
}
