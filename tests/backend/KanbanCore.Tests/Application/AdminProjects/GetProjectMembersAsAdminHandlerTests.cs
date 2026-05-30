using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetMembers;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class GetProjectMembersAsAdminHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private readonly Guid _projectId = Guid.NewGuid();

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly GetProjectMembersAsAdminHandler _handler;

        public GetProjectMembersAsAdminHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);

            _handler = new GetProjectMembersAsAdminHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object,
                _projectMemberRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnMembersIncludingInactive_WhenRequestorIsActiveAdmin()
        {
            var request = new GetProjectMembersAsAdminRequest(Page: 1, PageSize: 10);
            var joinedAt = DateTime.UtcNow;
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>
                {
                    new("member-user", "Member User", "member", "member@test.com", "Member", joinedAt, joinedAt.AddDays(1), false)
                },
                request.Page,
                request.PageSize,
                1,
                1);
            var response = new PagedResponse<ProjectMemberDto>(
                new List<ProjectMemberDto>
                {
                    new("member-user", "Member User", "member", "member@test.com", "Member", joinedAt, joinedAt.AddDays(1), false)
                },
                request.Page,
                request.PageSize,
                1,
                1);

            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectStatusAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectMemberRepository.Setup(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(_projectId, request, CancellationToken.None);

            result.Should().BeEquivalentTo(response);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(_projectId, new GetProjectMembersAsAdminRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsInactive()
        {
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(_projectId, new GetProjectMembersAsAdminRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectDoesNotExist()
        {
            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectStatusAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((false, false));

            var act = () => _handler.HandleAsync(_projectId, new GetProjectMembersAsAdminRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Project not found.");
            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnMembers_WhenProjectIsInactive()
        {
            var request = new GetProjectMembersAsAdminRequest(Page: 1, PageSize: 10);
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>(),
                request.Page,
                request.PageSize,
                0,
                0);

            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectStatusAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectMemberRepository.Setup(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var result = await _handler.HandleAsync(_projectId, request, CancellationToken.None);

            result.Items.Should().BeEmpty();
            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldPassStatusFilterToRepository()
        {
            var request = new GetProjectMembersAsAdminRequest(Status: MemberStatusFilterConstants.Inactive, Page: 1, PageSize: 10);
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>(),
                request.Page,
                request.PageSize,
                0,
                0);

            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectStatusAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _projectMemberRepository.Setup(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, false, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            await _handler.HandleAsync(_projectId, request, CancellationToken.None);

            _projectMemberRepository.Verify(x => x.GetProjectMembersForAdminAsync(_projectId, request.Page, request.PageSize, false, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateProjectId()
        {
            var act = () => _handler.HandleAsync(Guid.Empty, new GetProjectMembersAsAdminRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Project ID is required*");
            _userService.Verify(x => x.IsAdminAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.GetProjectStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private void SetupActiveAdmin()
        {
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
        }
    }
}
