using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class GetAllProjectsHandlerTests
    {
        private const string AdminUserId = "admin-user";

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly GetAllProjectsHandler _handler;

        public GetAllProjectsHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);

            _handler = new GetAllProjectsHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnProjects_WhenRequestorIsActiveAdmin()
        {
            var request = new GetAllProjectsRequest("launch", "active", "owner-user", 2, 5);
            var response = new PagedResponse<ProjectDetailsDto>(
                new List<ProjectDetailsDto>
                {
                    new(
                        Guid.NewGuid(),
                        "Project",
                        "Description",
                        "owner-user",
                        "owner@test.com",
                        "owner",
                        "Owner User",
                        true,
                        true,
                        null,
                        null,
                        DateTime.UtcNow,
                        DateTime.UtcNow,
                        null,
                        2,
                        3,
                        3)
                },
                request.Page,
                request.PageSize,
                6,
                2);

            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetAllProjectsAsync(request.Search, true, request.OwnerId, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var result = await _handler.HandleAsync(request, CancellationToken.None);

            result.Should().Be(response);
            _projectRepository.Verify(x => x.GetAllProjectsAsync(request.Search, true, request.OwnerId, request.Page, request.PageSize, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsInactive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(new GetAllProjectsRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _userService.Verify(x => x.IsAdminAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.GetAllProjectsAsync(It.IsAny<string?>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(new GetAllProjectsRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _projectRepository.Verify(x => x.GetAllProjectsAsync(It.IsAny<string?>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldValidatePagination()
        {
            var act = () => _handler.HandleAsync(new GetAllProjectsRequest(Page: 0, PageSize: 10), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>();
            _userService.Verify(x => x.IsActiveUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.GetAllProjectsAsync(It.IsAny<string?>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateStatusFilter()
        {
            var act = () => _handler.HandleAsync(new GetAllProjectsRequest(Status: "archived"), CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("Project status filter must be all, active, or inactive.");
            _userService.Verify(x => x.IsActiveUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.GetAllProjectsAsync(It.IsAny<string?>(), It.IsAny<bool?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
