using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using KanbanCore.Application.Features.Admin.Users.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class AdminUsersControllerTests
    {
        private const string AdminUserId = "admin-user";
        private const string TargetUserId = "target-user";

        [Fact]
        public async Task GetAll_ShouldReturnOk_WhenHandlerReturnsUsers()
        {
            var request = new GetAllUsersRequest("target", UserStatusFilterConstants.All, 1, 10);
            var response = new PagedResponse<UserDetailsDto>(
                new List<UserDetailsDto>
                {
                    new(TargetUserId, "target@test.com", "target", "Target User", DateTime.UtcNow, DateTime.UtcNow, null, true)
                },
                1,
                10,
                1,
                1);

            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.GetAllUsersAsync(request.Search, null, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetAllUsersHandler(currentUser.Object, userService.Object);
            var controller = new AdminUsersController();

            var result = await controller.GetAll(request, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
        }

        [Fact]
        public async Task Lookup_ShouldReturnOk_WhenHandlerReturnsUsers()
        {
            var request = new GetUserLookupRequest("target", 1, 10);
            var response = new PagedResponse<UserLookupDto>(
                new List<UserLookupDto>
                {
                    new(TargetUserId, "Target User", "target@test.com")
                },
                1,
                10,
                1,
                1);

            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.GetUserLookupAsync(request.Search, request.Page, request.PageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetUserLookupHandler(currentUser.Object, userService.Object);
            var controller = new AdminUsersController();

            var result = await controller.Lookup(request, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
        }

        [Fact]
        public async Task Deactivate_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            projectRepository.Setup(x => x.GetActiveProjectsOwnedByUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ActiveOwnedProjectDto>());

            var handler = new DeactivateUserHandler(currentUser.Object, userService.Object, projectRepository.Object, Mock.Of<ISecurityEventWriter>());
            var controller = new AdminUsersController();

            var result = await controller.Deactivate(TargetUserId, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            userService.Verify(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Reactivate_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, false, false));

            var handler = new ReactivateUserHandler(currentUser.Object, userService.Object, Mock.Of<ISecurityEventWriter>());
            var controller = new AdminUsersController();

            var result = await controller.Reactivate(TargetUserId, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            userService.Verify(x => x.ReactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(AdminUsersController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }
    }
}
