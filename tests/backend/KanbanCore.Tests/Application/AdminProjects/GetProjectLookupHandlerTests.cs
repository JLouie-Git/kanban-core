using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class GetProjectLookupHandlerTests
    {
        private const string AdminUserId = "admin-user";

        [Fact]
        public async Task HandleAsync_ShouldReturnProjectLookup_WhenRequestorIsActiveAdmin()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var request = new GetProjectLookupRequest("launch", 2, 5);
            var response = new PagedResponse<ProjectLookupDto>(
                new List<ProjectLookupDto>
                {
                    new(Guid.NewGuid(), "Launch Roadmap")
                },
                request.Page,
                request.PageSize,
                1,
                1);

            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectLookupAsync(request.Search, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetProjectLookupHandler(currentUser.Object, userService.Object, projectRepository.Object);

            var result = await handler.HandleAsync(request, CancellationToken.None);

            result.Should().BeSameAs(response);
            projectRepository.Verify(x => x.GetProjectLookupAsync(request.Search, request.Page, request.PageSize, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var handler = new GetProjectLookupHandler(currentUser.Object, userService.Object, projectRepository.Object);

            var act = () => handler.HandleAsync(new GetProjectLookupRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            projectRepository.Verify(x => x.GetProjectLookupAsync(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldValidatePagination()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var handler = new GetProjectLookupHandler(currentUser.Object, userService.Object, projectRepository.Object);

            var act = () => handler.HandleAsync(new GetProjectLookupRequest(Page: 0, PageSize: 10), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
            userService.Verify(x => x.IsActiveUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
