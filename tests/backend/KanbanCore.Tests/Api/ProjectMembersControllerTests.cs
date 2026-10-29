using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.ProjectMembers.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Remove;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class ProjectMembersControllerTests
    {
        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";

        [Fact]
        public async Task GetMembers_ShouldReturnOk_WhenHandlerReturnsMembers()
        {
            var projectId = Guid.NewGuid();
            var request = new GetProjectMembersRequest(Page: 1, PageSize: 10);
            var joinedAt = DateTime.UtcNow;
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>
                {
                    new(MemberId, "Member User", "member", "member@test.com", "Member", joinedAt, null, true)
                },
                1,
                10,
                1,
                1);
            var response = new PagedResponse<ProjectMemberDto>(
                new List<ProjectMemberDto>
                {
                    new(MemberId, "Member User", "member", "member@test.com", "Member", joinedAt, null, true)
                },
                1,
                10,
                1,
                1);

            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(MemberId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            projectMemberRepository.Setup(x => x.GetProjectMembersForActiveMemberAsync(projectId, 1, 10, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var handler = new GetProjectMembersHandler(
                projectMemberRepository.Object,
                projectRepository.Object,
                currentUser.Object);

            var controller = new ProjectMembersController();

            var result = await controller.GetMembers(projectId, handler, request, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().BeEquivalentTo(response);
        }

        [Fact]
        public async Task GetAvailableUsers_ShouldReturnOk_WhenHandlerReturnsUsers()
        {
            var projectId = Guid.NewGuid();
            var pagination = new PaginationRequest(1, 10);
            var response = new PagedResponse<AvailableUserDto>(
                new List<AvailableUserDto>
                {
                    new("available-user", "Available User", "available@test.com")
                },
                1,
                10,
                1,
                1);

            var projectRepository = new Mock<IProjectRepository>();
            var userService = new Mock<IUserService>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            userService.Setup(x => x.GetAvailableUsersForProjectAsync(projectId, "john", 1, 10, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var handler = new GetAvailableUsersHandler(
                projectRepository.Object,
                userService.Object,
                currentUser.Object);

            var controller = new ProjectMembersController();

            var result = await controller.GetAvailableUsers(projectId, handler, "john", pagination, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(response);
        }

        [Fact]
        public async Task AddMember_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var projectId = Guid.NewGuid();
            var request = new AddProjectMemberRequest(MemberId);
            var project = CreateOwnedProject(projectId);

            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var projectAccessService = new Mock<IProjectAccessService>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, string, CancellationToken, Action<Project>, Guid?>((p, userId, _, record, _) => { p.AddMember(userId); record(p); })
                .ReturnsAsync(true);

            var handler = new AddProjectMemberHandler(
                userService.Object,
                projectRepository.Object,
                projectMemberRepository.Object,
                projectAccessService.Object,
                currentUser.Object, Mock.Of<IActivityRecorder>());

            var controller = new ProjectMembersController();

            var result = await controller.AddMember(projectId, request, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            projectMemberRepository.Verify(x => x.AddMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task AddMembersBulk_ShouldReturnOk_WhenHandlerReturnsStatuses()
        {
            var projectId = Guid.NewGuid();
            var request = new AddProjectMembersRequest(new[] { "eligible-user", "former-member" });
            var project = CreateOwnedProject(projectId);
            project.AddMember("former-member");
            project.RemoveMember("former-member");

            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var projectAccessService = new Mock<IProjectAccessService>();
            var userService = new Mock<IUserService>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            userService.Setup(x => x.GetExistingUsersStatusAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExistingUserStatusDto>
                {
                    new("eligible-user", true, false),
                    new("former-member", true, false)
                });
            projectMemberRepository.Setup(x => x.GetUserIdsAtProjectLimitAsync(
                    It.Is<IReadOnlyCollection<string>>(ids => ids.Count == 1 && ids.Contains("eligible-user")),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new HashSet<string>());
            projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, "eligible-user", It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, string, CancellationToken, Action<Project>, Guid?>((p, userId, _, record, _) => { p.AddMember(userId); record(p); })
                .ReturnsAsync(true);

            var handler = new AddProjectMembersHandler(
                projectMemberRepository.Object,
                projectRepository.Object,
                projectAccessService.Object,
                userService.Object,
                currentUser.Object, Mock.Of<IActivityRecorder>());

            var controller = new ProjectMembersController();

            var result = await controller.AddMembersBulk(projectId, handler, request, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<AddProjectMembersResponse>().Subject;
            response.Results.Should().BeEquivalentTo(new[]
            {
                new AddProjectMemberResult("eligible-user", AddProjectMemberStatus.Added),
                new AddProjectMemberResult("former-member", AddProjectMemberStatus.ReactivateRequired)
            });
        }

        [Fact]
        public async Task RemoveMember_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var projectId = Guid.NewGuid();
            var project = CreateOwnedProject(projectId);
            project.AddMember(MemberId);

            var projectAccessService = new Mock<IProjectAccessService>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            projectRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new RemoveProjectMemberHandler(
                projectAccessService.Object,
                projectRepository.Object,
                currentUser.Object, Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());

            var controller = new ProjectMembersController();

            var result = await controller.RemoveMember(projectId, MemberId, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ReactivateMember_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var projectId = Guid.NewGuid();
            var project = CreateOwnedProject(projectId);
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);

            var userService = new Mock<IUserService>();
            var projectRepository = new Mock<IProjectRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var projectAccessService = new Mock<IProjectAccessService>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            userService.Setup(x => x.GetUserStatusAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(MemberId, true, false));
            projectMemberRepository.Setup(x => x.HasReachedProjectLimitAsync(MemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            projectMemberRepository.Setup(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, string, CancellationToken, Action<Project>, Guid?>((p, userId, _, record, _) => { p.RejoinMember(userId); record(p); })
                .ReturnsAsync(true);

            var handler = new ReactivateProjectMemberHandler(
                userService.Object,
                projectRepository.Object,
                projectMemberRepository.Object,
                projectAccessService.Object,
                currentUser.Object, Mock.Of<IActivityRecorder>());

            var controller = new ProjectMembersController();

            var result = await controller.ReactivateMember(projectId, MemberId, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            projectMemberRepository.Verify(x => x.RejoinMemberIfWithinProjectLimitAsync(project, MemberId, It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(ProjectMembersController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }

        private static Project CreateOwnedProject(Guid projectId)
        {
            var project = new Project("Project", "Description", OwnerId);
            typeof(Project).GetProperty(nameof(Project.Id))!.SetValue(project, projectId);
            return project;
        }
    }
}
