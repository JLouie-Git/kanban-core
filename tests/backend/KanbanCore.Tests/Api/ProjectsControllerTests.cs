using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class ProjectsControllerTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task GetMine_ShouldPassOwnershipFilterAndReturnPagedProjects(bool ownedByMe)
        {
            const string userId = "User-123";
            var project = new Project("Project", "Description", userId);
            var repository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(userId);
            repository.Setup(x => x.GetMyProjectOverviewsAsync(userId, 2, 5, ownedByMe, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectListItemReadModel>(
                    new[]
                    {
                        new ProjectListItemReadModel(project.Id, project.Name, project.Description, project.IsActive, project.UpdatedAt, 0, 1)
                    },
                    2,
                    5,
                    6,
                    2));

            var handler = new GetMyProjectHandler(repository.Object, currentUser.Object);
            var controller = new ProjectsController();

            var result = await controller.GetMine(handler, new PaginationRequest(2, 5), CancellationToken.None, ownedByMe);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<PagedResponse<GetMyProjectResponse>>().Subject;
            response.Items.Should().ContainSingle(x => x.Id == project.Id);
            response.Page.Should().Be(2);
            response.PageSize.Should().Be(5);
            response.TotalCount.Should().Be(6);
            response.TotalPages.Should().Be(2);
        }

        [Fact]
        public async Task Deactivate_ShouldThrow_WhenVersionIsMissing()
        {
            var repository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();
            var handler = new DeactivateProjectHandler(repository.Object, currentUser.Object,
                Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());
            var controller = new ProjectsController();

            var act = async () => await controller.Deactivate(
                Guid.NewGuid(),
                null,
                handler,
                CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Version is required*");
            repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Reactivate_ShouldThrow_WhenVersionIsMissing()
        {
            var repository = new Mock<IProjectRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var currentUser = new Mock<ICurrentUser>();
            var handler = new ReactivateProjectHandler(
                repository.Object,
                projectMemberRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>());
            var controller = new ProjectsController();

            var act = async () => await controller.Reactivate(
                Guid.NewGuid(),
                null,
                handler,
                CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Version is required*");
            repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task TransferOwner_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            const string ownerId = "owner-user";
            const string targetUserId = "target-user";
            var project = new Project("Project", "Description", ownerId);
            project.AddMember(targetUserId);
            var repository = new Mock<IProjectRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var userService = new Mock<IUserService>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(ownerId);
            repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, ownerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            projectMemberRepository
                .Setup(x => x.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    targetUserId,
                    It.IsAny<bool>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<Action<Project, string>>(),
                    It.IsAny<Guid?>()))
                .Callback<Project, string, bool, CancellationToken, Action<Project, string>, Guid?>((transferProject, newOwnerId, transferAsAdmin, _, recordActivity, activityId) =>
                {
                    if (transferAsAdmin)
                        transferProject.TransferOwnershipAsAdmin(newOwnerId);
                    else
                        transferProject.TransferOwnership(newOwnerId);
                })
                .Returns(Task.CompletedTask);
            userService.Setup(x => x.GetUserStatusAsync(targetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new KanbanCore.Application.Features.ProjectMembers.Common.ExistingUserStatusDto(targetUserId, true, false));

            var handler = new TransferProjectOwnerHandler(
                repository.Object,
                projectMemberRepository.Object,
                userService.Object,
                currentUser.Object, Mock.Of<ISecurityEventWriter>(), Mock.Of<IActivityRecorder>());
            var controller = new ProjectsController();

            var result = await controller.TransferOwner(
                project.Id,
                new TransferProjectOwnerRequest(targetUserId),
                handler,
                CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            project.OwnerUserId.Should().Be(targetUserId);
        }
    }
}
