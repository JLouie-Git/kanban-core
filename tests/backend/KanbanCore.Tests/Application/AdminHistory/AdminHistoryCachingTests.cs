using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;
using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Moq;

namespace KanbanCore.Tests.Application.AdminHistory;

public sealed class AdminHistoryCachingTests : IDisposable
{
    private const string AdminId = "admin";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IUserService> _users = new();
    private readonly Mock<IUserRegistrationHistoryRepository> _registrations = new();
    private readonly Mock<IProjectRepository> _projects = new();
    private readonly MemoryCache _cache;

    public AdminHistoryCachingTests()
    {
        _cache = new MemoryCache(new MemoryCacheOptions { Clock = _clock });
        _currentUser.SetupGet(user => user.UserId).Returns(AdminId);
        _users.Setup(users => users.GetUserStatusAsync(AdminId, Ct))
            .ReturnsAsync(new ExistingUserStatusDto(AdminId, IsActive: true, IsAdmin: true));
        _registrations.Setup(repository => repository.CountByPeriodAsync(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<HistoryDateRange>(), Ct))
            .ReturnsAsync([]);
        _projects.Setup(repository => repository.CountProjectCreationsByPeriodAsync(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<HistoryDateRange>(), Ct))
            .ReturnsAsync([]);
    }

    [Fact]
    public async Task Histories_ShouldShareResultsAcrossRequestsUntilAbsoluteExpiration()
    {
        var initialTime = _clock.UtcNow.UtcDateTime;
        var registrations = await RegistrationHandler().HandleAsync(null, Ct);
        var projects = await ProjectHandler().HandleAsync(null, Ct);
        registrations.CalculatedAtUtc.Should().Be(initialTime);
        projects.CalculatedAtUtc.Should().Be(initialTime);

        _clock.UtcNow = _clock.UtcNow.AddMinutes(59);
        var cachedRegistrations = await RegistrationHandler().HandleAsync(nameof(HistoryDateRange.CurrentYear), Ct);
        var cachedProjects = await ProjectHandler().HandleAsync(nameof(HistoryDateRange.CurrentYear), Ct);
        cachedRegistrations.Should().BeSameAs(registrations);
        cachedProjects.Should().BeSameAs(projects);
        VerifyAggregations(Times.Once());

        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        var refreshedRegistrations = await RegistrationHandler().HandleAsync(null, Ct);
        var refreshedProjects = await ProjectHandler().HandleAsync(null, Ct);
        refreshedRegistrations.CalculatedAtUtc.Should().Be(initialTime.AddHours(1));
        refreshedProjects.CalculatedAtUtc.Should().Be(initialTime.AddHours(1));
        VerifyAggregations(Times.Exactly(2));
    }

    [Theory]
    [InlineData(HistoryDateRange.Last30Days, 2026, 1, 16)]
    [InlineData(HistoryDateRange.CurrentYear, 2026, 2, 1)]
    [InlineData(HistoryDateRange.CurrentYear, 2027, 1, 1)]
    [InlineData(HistoryDateRange.Past5Years, 2027, 1, 1)]
    public async Task Histories_ShouldRecalculateWhenUtcQueryWindowChanges(
        HistoryDateRange range, int year, int month, int day)
    {
        var boundary = new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);
        _clock.UtcNow = boundary.AddMinutes(-1);
        await RegistrationHandler().HandleAsync(range.ToString(), Ct);
        await ProjectHandler().HandleAsync(range.ToString(), Ct);

        _clock.UtcNow = boundary;
        var registrations = await RegistrationHandler().HandleAsync(range.ToString(), Ct);
        var projects = await ProjectHandler().HandleAsync(range.ToString(), Ct);

        registrations.CalculatedAtUtc.Should().Be(boundary.UtcDateTime);
        projects.CalculatedAtUtc.Should().Be(boundary.UtcDateTime);
        VerifyAggregations(Times.Exactly(2));
    }

    [Fact]
    public async Task Histories_ShouldKeepRangeSelectionsSeparateEvenWithIdenticalQueryBoundaries()
    {
        _clock.UtcNow = new DateTimeOffset(2026, 1, 30, 12, 0, 0, TimeSpan.Zero);

        var dailyRegistrations = await RegistrationHandler().HandleAsync(nameof(HistoryDateRange.Last30Days), Ct);
        var monthlyRegistrations = await RegistrationHandler().HandleAsync(nameof(HistoryDateRange.CurrentYear), Ct);
        var dailyProjects = await ProjectHandler().HandleAsync(nameof(HistoryDateRange.Last30Days), Ct);
        var monthlyProjects = await ProjectHandler().HandleAsync(nameof(HistoryDateRange.CurrentYear), Ct);

        dailyRegistrations.Periods.Should().HaveCount(30);
        monthlyRegistrations.Periods.Should().HaveCount(12);
        dailyProjects.Periods.Should().HaveCount(30);
        monthlyProjects.Periods.Should().HaveCount(12);
        VerifyAggregations(Times.Exactly(2));
    }

    [Fact]
    public async Task Histories_ShouldRetryAfterAnAggregationFailsAndPreserveTheOtherGraph()
    {
        _registrations.SetupSequence(repository => repository.CountByPeriodAsync(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), HistoryDateRange.CurrentYear, Ct))
            .ThrowsAsync(new InvalidOperationException("Aggregation failed."))
            .ReturnsAsync([]);
        var projects = await ProjectHandler().HandleAsync(null, Ct);

        var failedRequest = () => RegistrationHandler().HandleAsync(null, Ct);
        await failedRequest.Should().ThrowAsync<InvalidOperationException>();

        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        var registrations = await RegistrationHandler().HandleAsync(null, Ct);
        registrations.CalculatedAtUtc.Should().Be(_clock.UtcNow.UtcDateTime);
        var cachedProjects = await ProjectHandler().HandleAsync(null, Ct);
        cachedProjects.Should().BeSameAs(projects);
        _registrations.Verify(repository => repository.CountByPeriodAsync(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(), HistoryDateRange.CurrentYear, Ct), Times.Exactly(2));
        _projects.Verify(repository => repository.CountProjectCreationsByPeriodAsync(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(), HistoryDateRange.CurrentYear, Ct), Times.Once());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Histories_ShouldRejectUnauthorizedRequestorsEvenWhenCached(bool isActive, bool isAdmin)
    {
        await RegistrationHandler().HandleAsync(null, Ct);
        await ProjectHandler().HandleAsync(null, Ct);
        _users.Setup(users => users.GetUserStatusAsync(AdminId, Ct))
            .ReturnsAsync(new ExistingUserStatusDto(AdminId, isActive, isAdmin));

        var registrations = () => RegistrationHandler().HandleAsync(null, Ct);
        var projects = () => ProjectHandler().HandleAsync(null, Ct);
        await registrations.Should().ThrowAsync<ForbiddenException>();
        await projects.Should().ThrowAsync<ForbiddenException>();
        VerifyAggregations(Times.Once());
    }

    public void Dispose() => _cache.Dispose();

    private GetUserRegistrationHistoryHandler RegistrationHandler() =>
        new(_currentUser.Object, _users.Object, _registrations.Object, _clock, _cache);

    private GetProjectCreationHistoryHandler ProjectHandler() =>
        new(_currentUser.Object, _users.Object, _projects.Object, _clock, _cache);

    private void VerifyAggregations(Times times)
    {
        _registrations.Verify(repository => repository.CountByPeriodAsync(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<HistoryDateRange>(), Ct), times);
        _projects.Verify(repository => repository.CountProjectCreationsByPeriodAsync(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<HistoryDateRange>(), Ct), times);
    }

    private sealed class TestClock : TimeProvider, ISystemClock
    {
        public TestClock(DateTimeOffset now)
        {
            UtcNow = now;
        }

        public DateTimeOffset UtcNow { get; set; }
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
