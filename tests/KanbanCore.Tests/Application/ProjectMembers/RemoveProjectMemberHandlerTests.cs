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
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly RemoveProjectMemberHandler _handler;

        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";

        public RemoveProjectMemberHandlerTests()
        {
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new RemoveProjectMemberHandler(_projectRepository.Object, _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivateMember_WhenProjectIsActive()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            project.Members.Single(x => x.UserId == MemberId).IsActive.Should().BeFalse();
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTryingToRemoveOwner()
        {
            var project = CreateOwnedProject();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = () => _handler.HandleAsync(project.Id, OwnerId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*owner cannot be removed*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = CreateOwnedProject();
            project.AddMember(MemberId);
            project.Deactivate();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = () => _handler.HandleAsync(project.Id, MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*inactive project*");

            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
        {
            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(It.IsAny<Guid>(), OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = () => _handler.HandleAsync(Guid.NewGuid(), MemberId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");
        }

        private static Project CreateOwnedProject()
            => new("Project", "Description", OwnerId);
    }
}
