using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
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
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);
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
            _projectMemberRepository.Setup(x => x.GetProjectMembersForActiveMemberAsync(projectId, 1, 10, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(projectId, request, CancellationToken.None);

            result.Should().BeEquivalentTo(expected);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnAllMembers_WhenRequestorIsOwner()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);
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
            _projectMemberRepository.Setup(x => x.GetProjectMembersForOwnerAsync(projectId, 1, 10, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(projectId, request, CancellationToken.None);

            result.Should().BeEquivalentTo(expected);
            _projectMemberRepository.Verify(x => x.IsProjectMember(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldPassStatusFilterToRepository()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Status: MemberStatusFilterConstants.Active, Page: 1, PageSize: 10);
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>(),
                1,
                10,
                0,
                0);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectMemberRepository.Setup(x => x.GetProjectMembersForActiveMemberAsync(projectId, 1, 10, true, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            await _handler.HandleAsync(projectId, request, CancellationToken.None);

            _projectMemberRepository.Verify(x => x.GetProjectMembersForActiveMemberAsync(projectId, 1, 10, true, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectUnknownStatusFilter()
        {
            const string invalidStatus = "archived";
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Status: invalidStatus, Page: 1, PageSize: 10);

            var act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*all, active, or inactive*");
            _projectRepository.Verify(x => x.CanAccessProjectAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyProjectMembersWereNotLoaded();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenRequestorIsNotAMember()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyProjectMembersWereNotLoaded();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenRequestorIsAFormerMember()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyProjectMembersWereNotLoaded();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenProjectDoesNotExist()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((false, false));

            var act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");

            VerifyProjectMembersWereNotLoaded();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactiveAndRequestorIsNotOwner()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, RequestorId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");

            VerifyProjectMembersWereNotLoaded();
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnAllMembers_WhenProjectIsInactiveAndRequestorIsOwner()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);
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

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);
            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectMemberRepository.Setup(x => x.GetProjectMembersForOwnerAsync(projectId, 1, 10, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(projectId, request, CancellationToken.None);

            result.TotalCount.Should().Be(2);
            result.Items.Should().Contain(x => x.UserId == OwnerId);
            result.Items.Should().Contain(x => x.UserId == "former-member" && !x.IsActive);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForOwnerAsync(projectId, 1, 10, null, null, It.IsAny<CancellationToken>()), Times.Once);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForActiveMemberAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private void VerifyProjectMembersWereNotLoaded()
        {
            _projectMemberRepository.Verify(x => x.GetProjectMembersForActiveMemberAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForOwnerAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
