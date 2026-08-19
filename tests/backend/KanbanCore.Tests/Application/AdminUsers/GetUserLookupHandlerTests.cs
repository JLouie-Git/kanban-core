using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using Moq;

namespace KanbanCore.Tests.Application.AdminUsers
{
    public class GetUserLookupHandlerTests
    {
        private const string AdminUserId = "admin-user";

        [Fact]
        public async Task HandleAsync_ShouldReturnUserLookup_WhenRequestorIsActiveAdmin()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var request = new GetUserLookupRequest("owner", 2, 5);
            var response = new PagedResponse<UserLookupDto>(
                new List<UserLookupDto>
                {
                    new("target-user", "Target User", "target@test.com")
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
            userService.Setup(x => x.GetUserLookupAsync(request.Search, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetUserLookupHandler(currentUser.Object, userService.Object);

            var result = await handler.HandleAsync(request, CancellationToken.None);

            result.Should().BeSameAs(response);
            userService.Verify(x => x.GetUserLookupAsync(request.Search, request.Page, request.PageSize, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var handler = new GetUserLookupHandler(currentUser.Object, userService.Object);

            var act = () => handler.HandleAsync(new GetUserLookupRequest(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            userService.Verify(x => x.GetUserLookupAsync(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldValidatePagination()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var handler = new GetUserLookupHandler(currentUser.Object, userService.Object);

            var act = () => handler.HandleAsync(new GetUserLookupRequest(Page: 0, PageSize: 10), CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
            userService.Verify(x => x.IsActiveUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
