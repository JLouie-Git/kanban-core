using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Activities;

public sealed class GetProjectActivitiesHandlerTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task Read_AppliesExistingProjectAccessBeforeLoadingHistory(bool canAccess, bool exists, bool owner)
    {
        var projectId = Guid.NewGuid();
        var projects = new Mock<IProjectRepository>(MockBehavior.Strict);
        var activities = new Mock<IActivityReadRepository>(MockBehavior.Strict);
        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(user => user.UserId).Returns("reader");
        projects.Setup(repository => repository.CanAccessProjectAsync(projectId, "reader", default)).ReturnsAsync(canAccess);
        projects.Setup(repository => repository.GetProjectStatusAsync(projectId, default)).ReturnsAsync((exists, false));
        projects.Setup(repository => repository.IsProjectOwnerAsync(projectId, "reader", default)).ReturnsAsync(owner);
        var expected = new PagedResponse<ActivityResponse>([], 1, 20, 0, 0);
        activities.Setup(repository => repository.GetProjectPageAsync(projectId, 1, 20, default, null)).ReturnsAsync(expected);
        var handler = new GetProjectActivitiesHandler(activities.Object, projects.Object, currentUser.Object);
        var operation = () => handler.HandleAsync(projectId, new(), default);

        if (!canAccess || !exists)
            await operation.Should().ThrowAsync<NotFoundException>();
        else if (!owner)
            await operation.Should().ThrowAsync<ConflictException>();
        else
            (await operation()).Should().BeSameAs(expected);

        var expectedReads = canAccess && exists && owner ? Times.Once() : Times.Never();
        activities.Verify(repository => repository.GetProjectPageAsync(projectId, 1, 20, default, null), expectedReads);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task InvalidPagination_DoesNotReadProjectsOrHistory(int page, int pageSize)
    {
        var projects = new Mock<IProjectRepository>(MockBehavior.Strict);
        var activities = new Mock<IActivityReadRepository>(MockBehavior.Strict);
        var handler = new GetProjectActivitiesHandler(activities.Object, projects.Object, Mock.Of<ICurrentUser>());
        var operation = () => handler.HandleAsync(Guid.NewGuid(), new(page, pageSize), default);
        await operation.Should().ThrowAsync<ArgumentOutOfRangeException>();
        projects.VerifyNoOtherCalls();
        activities.VerifyNoOtherCalls();
    }
}
