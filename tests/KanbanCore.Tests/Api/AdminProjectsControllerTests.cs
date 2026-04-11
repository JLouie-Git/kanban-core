using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Admin.Projects.Reactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class AdminProjectsControllerTests
    {
        private const string AdminUserId = "admin-user";
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task ReactivateProject_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();

            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectOverviewAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var handler = new ReactivateProjectAsAdminHandler(currentUser.Object, userService.Object, projectRepository.Object);
            var controller = new AdminProjectsController();

            var result = await controller.ReactivateProject(project.Id, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void ReactivateProject_ShouldUseProjectOnlyRoute()
        {
            var method = typeof(AdminProjectsController).GetMethod(nameof(AdminProjectsController.ReactivateProject));

            var route = method!.GetCustomAttributes(typeof(HttpPatchAttribute), inherit: true)
                .Should().ContainSingle()
                .Subject.Should().BeOfType<HttpPatchAttribute>().Subject;

            route.Template.Should().Be("{projectId:guid}/reactivate");
        }
    }
}
