using KanbanCore.Application.Features.ProjectMembers.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.Remove;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class RemoveProjectMemberHandlerTests
    {
        private readonly Mock<IProjectAccessService> _projectAccessService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly RemoveProjectMemberHandler _handler;

        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";

        public RemoveProjectMemberHandlerTests()
        {
            _projectAccessService = new Mock<IProjectAccessService>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new RemoveProjectMemberHandler(_projectAccessService.Object, _projectRepository.Object, _currentUser.Object, Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivateMember_WhenProjectIsActive()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeFalse();
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldSucceedWithoutSave_WhenMemberIsAlreadyInactive()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);
            var member = project.Members.Single(x => x.UserId == MemberId);
            var leftAt = member.LeftAt;

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            member.IsActive.Should().BeFalse();
            member.LeftAt.Should().Be(leftAt);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTryingToRemoveOwner()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = () => _handler.HandleAsync(project.Id, OwnerId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*owner cannot be removed*");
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

            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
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
