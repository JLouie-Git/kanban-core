using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetDetails;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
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
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectWithMembersAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            projectMemberRepository
                .Setup(x => x.ReactivateProjectWithMemberLimitAsync(project, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, CancellationToken, Action<Project>, Guid?>((reactivatedProject, _, recordActivity, _) =>
                {
                    reactivatedProject.Activate();
                    recordActivity(reactivatedProject);
                })
                .ReturnsAsync(true);

            var handler = new ReactivateProjectAsAdminHandler(
                currentUser.Object,
                userService.Object,
                projectRepository.Object,
                projectMemberRepository.Object, Mock.Of<ISecurityEventWriter>(),
                Mock.Of<IActivityRecorder>());
            var controller = new AdminProjectsController();

            var result = await controller.ReactivateProject(project.Id, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            projectMemberRepository.Verify(x => x.ReactivateProjectWithMemberLimitAsync(
                project,
                It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task GetProjectDetails_ShouldReturnOk_WhenHandlerSucceeds()
        {
            var projectId = Guid.NewGuid();
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var response = new ProjectDetailsDto(
                projectId,
                "Project",
                "Description",
                OwnerId,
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
                1,
                2,
                2);

            currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectDetailsAsAdminAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetProjectDetailsAsAdminHandler(currentUser.Object, userService.Object, projectRepository.Object);
            var controller = new AdminProjectsController();

            var result = await controller.GetProjectDetails(projectId, handler, CancellationToken.None);

            result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().Be(response);
        }

        [Fact]
        public async Task Lookup_ShouldReturnOk_WhenHandlerSucceeds()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var request = new GetProjectLookupRequest("project", 1, 10);
            var response = new PagedResponse<ProjectLookupDto>(
                new List<ProjectLookupDto>
                {
                    new(Guid.NewGuid(), "Project")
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
            var controller = new AdminProjectsController();

            var result = await controller.Lookup(request, handler, CancellationToken.None);

            result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().Be(response);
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

        [Fact]
        public void GetProjectDetails_ShouldUseProjectRoute()
        {
            var method = typeof(AdminProjectsController).GetMethod(nameof(AdminProjectsController.GetProjectDetails));

            var route = method!.GetCustomAttributes(typeof(HttpGetAttribute), inherit: true)
                .Should().ContainSingle()
                .Subject.Should().BeOfType<HttpGetAttribute>().Subject;

            route.Template.Should().Be("{projectId:guid}");
        }
    }
}
