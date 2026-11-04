using KanbanCore.Application.Features.ProjectMembers.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using Moq;

namespace KanbanCore.Tests.Application.AdminUsers
{
    public class GetAllUsersHandlerTests
    {
        private const string AdminUserId = "admin-user";

        [Fact]
        public async Task HandleAsync_ShouldPassRequestorToUserService()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var request = new GetAllUsersRequest("target", UserStatusFilterConstants.Active, 2, 5);
            var response = new PagedResponse<UserDetailsDto>(
                new List<UserDetailsDto>
                {
                    new("target-user", "target@test.com", "target", "Target User", DateTime.UtcNow, DateTime.UtcNow, null, true)
                },
                request.Page,
                request.PageSize,
                1,
                1);

            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.GetUserStatusAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(AdminUserId, true, true));

            userService.Setup(x => x.GetAllUsersAsync(request.Search, true, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetAllUsersHandler(currentUser.Object, userService.Object);

            var result = await handler.HandleAsync(request, CancellationToken.None);

            result.Should().BeSameAs(response);
            userService.Verify(x => x.GetAllUsersAsync(request.Search, true, request.Page, request.PageSize, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsInactive()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var request = new GetAllUsersRequest(Page: 1, PageSize: 10);

            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.GetUserStatusAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(AdminUserId, false, false));

            var handler = new GetAllUsersHandler(currentUser.Object, userService.Object);

            var act = () => handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
        }
    }
}
