using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AccountActivities;

public sealed class GetAccountActivitiesHandlerTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(null, null)]
    public async Task AdminRetrieval_RejectsCurrentUnauthorizedStatusBeforeLookingUpTarget(bool? active, bool? admin)
    {
        var current = new Mock<ICurrentUser>();
        current.SetupGet(user => user.UserId).Returns("caller");
        var users = new Mock<IUserService>(MockBehavior.Strict);
        users.Setup(service => service.GetUserStatusAsync("caller", CancellationToken.None))
            .ReturnsAsync(active.HasValue ? new ExistingUserStatusDto("caller", active.Value, admin!.Value) : null);
        var activities = new Mock<IAccountActivityReadRepository>(MockBehavior.Strict);
        var handler = new GetAccountActivitiesHandler(activities.Object, current.Object, users.Object);

        var act = () => handler.HandleAsAdminAsync("target", new(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        users.Verify(service => service.UserExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        activities.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SelfRetrieval_UsesAuthenticationIdAndPassesCancellationAndFilters()
    {
        using var cancellation = new CancellationTokenSource();
        var ct = cancellation.Token;
        var current = new Mock<ICurrentUser>();
        current.SetupGet(user => user.UserId).Returns("authenticated-account");
        var activities = new Mock<IAccountActivityReadRepository>(MockBehavior.Strict);
        var users = new Mock<IUserService>(MockBehavior.Strict);
        var filters = new ActivityFilterRequest { SystemOnly = true };
        var response = new AccountActivityPageResponse([], false, null);
        activities.Setup(repository => repository.GetPageAsync("authenticated-account", 10, "cursor", ct, filters))
            .ReturnsAsync(response);
        var handler = new GetAccountActivitiesHandler(activities.Object, current.Object, users.Object);

        var result = await handler.HandleMineAsync(new(10) { Cursor = "cursor" }, ct, filters);

        result.Should().BeSameAs(response);
        users.VerifyNoOtherCalls();
    }
}
