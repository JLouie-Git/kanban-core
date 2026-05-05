using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class ProjectsControllerTests
    {
        [Fact]
        public async Task Deactivate_ShouldThrow_WhenVersionIsMissing()
        {
            var repository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();
            var handler = new DeactivateProjectHandler(repository.Object, currentUser.Object);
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
            var currentUser = new Mock<ICurrentUser>();
            var handler = new ReactivateProjectHandler(repository.Object, currentUser.Object);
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
    }
}
