using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class GetProjectMembersHandlerTests
    {
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetProjectMembersHandler _handler;

        private const string RequestorId = "member-user";
        private const string OwnerId = "owner-user";

        public GetProjectMembersHandlerTests()
        {
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(RequestorId);

            _handler = new GetProjectMembersHandler(
                _projectMemberRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnPagedMembers_WhenRequestorBelongsToActiveProject()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);
            var joinedAt = DateTime.UtcNow;
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>
                {
                    new("member-1", "Member One", "member1", "member1@test.com", "Member", joinedAt, null, true)
                },
                1,
                10,
                1,
                1);
            var expected = new PagedResponse<ProjectMemberDto>(
                new List<ProjectMemberDto>
                {
                    new("member-1", "Member One", "member1", "member1@test.com", "Member", joinedAt, null, true)
                },
                1,
                10,
                1,
                1);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectMemberRepository.Setup(x => x.GetProjectMembersAsync(projectId, 1, 10, false, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            result.Should().BeEquivalentTo(expected);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnAllMembers_WhenRequestorIsOwner()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);
            var joinedAt = DateTime.UtcNow;
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>
                {
                    new(OwnerId, "Owner", "owner", "owner@test.com", "Owner", joinedAt, null, true),
                    new("former-member", "Former Member", "former", "former@test.com", "Member", joinedAt.AddDays(-1), joinedAt, false)
                },
                1,
                10,
                2,
                1);
            var expected = new PagedResponse<ProjectMemberDto>(
                new List<ProjectMemberDto>
                {
                    new(OwnerId, "Owner", "owner", "owner@test.com", "Owner", joinedAt, null, true),
                    new("former-member", "Former Member", "former", "former@test.com", "Member", joinedAt.AddDays(-1), joinedAt, false)
                },
                1,
                10,
                2,
                1);

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);
            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectMemberRepository.Setup(x => x.GetProjectMembersAsync(projectId, 1, 10, true, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            result.Should().BeEquivalentTo(expected);
            _projectMemberRepository.Verify(x => x.IsProjectMember(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenRequestorIsNotAMember()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetProjectMembersAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenRequestorIsAFormerMember()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetProjectMembersAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenProjectDoesNotExist()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((false, false));

            var act = () => _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            _projectMemberRepository.Verify(x => x.GetProjectMembersAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));

            var act = () => _handler.HandleAsync(projectId, pagination, null, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");

            _projectMemberRepository.Verify(x => x.GetProjectMembersAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
