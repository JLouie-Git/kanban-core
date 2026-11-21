using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class HandlerValidationQueryTests : IntegrationTestBase
{
    public HandlerValidationQueryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("task update")]
    [InlineData("task position")]
    [InlineData("task active state")]
    [InlineData("column update")]
    [InlineData("column deletion")]
    [InlineData("status update")]
    [InlineData("status deletion")]
    [InlineData("project access")]
    [InlineData("user status")]
    [InlineData("bulk user status")]
    [InlineData("task assignee")]
    public async Task ValidationRead_ReturnsRequiredDataInOneQuery(string operation)
    {
        await using var seed = CreateKanbanDbContext();
        var project = new Project("Project", "Query count regression", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var otherColumn = board.AddColumn("Other");
        var status = board.AddStatus("Open");
        var otherStatus = board.AddStatus("Ready");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        var otherTask = new TaskItem(board.Id, column.Id, status.Id, "Other task", 2, DateTime.UtcNow);
        seed.AddRange(project, board, task, otherTask, new ProjectMember(project.Id, "member", "Member"));
        await seed.SaveChangesAsync();

        await using var identitySeed = CreateAppDbContext();
        var user = new ApplicationUser { Id = "member", UserName = "member", NormalizedUserName = "MEMBER" };
        user.SetDisplayName("Member");
        identitySeed.AddRange(user,
            new IdentityRole(ApplicationUserRoles.Admin) { Id = "admin-role", NormalizedName = ApplicationUserRoles.Admin.ToUpperInvariant() },
            new IdentityUserRole<string> { UserId = user.Id, RoleId = "admin-role" });
        await identitySeed.SaveChangesAsync();

        var counter = new QueryCounter();
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString).AddInterceptors(counter).Options;
        var identityOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString).AddInterceptors(counter).Options;
        await using var db = new KanbanDbContext(options);
        await using var identity = new AppDbContext(identityOptions);
        var tasks = new TaskRepository(db, identity);
        var columns = new ColumnRepository(db);
        var statuses = new StatusRepository(db);
        var users = new UserService(db, identity, Options.Create(new ProjectOptions()), new CurrentUser());

        switch (operation)
        {
            case "task update":
                var update = await tasks.GetTaskUpdateContextAsync(board.Id, task.Id, "owner", otherStatus.Id, "Other task", "member", default);
                update.Should().NotBeNull();
                update!.Task.Board.Project.Id.Should().Be(project.Id);
                update.TitleExists.Should().BeTrue();
                update.IsAssigneeMember.Should().BeTrue();
                update.IsColumnInactive.Should().BeFalse();
                update.IsStatusActive.Should().BeTrue();
                break;
            case "task position":
                var position = await tasks.GetTaskPositionContextAsync(board.Id, task.Id, "owner", otherColumn.Id, default);
                position!.Task.Id.Should().Be(task.Id);
                position.IsTargetColumnActive.Should().BeTrue();
                break;
            case "task active state":
                var activeState = await tasks.GetTaskActiveStateContextAsync(board.Id, task.Id, "owner", default);
                activeState!.Task.Id.Should().Be(task.Id);
                activeState.IsColumnInactive.Should().BeFalse();
                activeState.IsStatusInactive.Should().BeFalse();
                break;
            case "column update":
                var columnUpdate = await columns.GetColumnUpdateContextAsync(column.Id, "owner", otherColumn.Name, default);
                columnUpdate!.Column.Board.Project.Id.Should().Be(project.Id);
                columnUpdate.NameExists.Should().BeTrue();
                break;
            case "column deletion":
                var columnDeletion = await columns.GetColumnDeletionContextAsync(column.Id, "owner", default);
                columnDeletion!.Column.Id.Should().Be(column.Id);
                columnDeletion.HasTasks.Should().BeTrue();
                break;
            case "status update":
                var statusUpdate = await statuses.GetStatusUpdateContextAsync(status.Id, "owner", otherStatus.Name, default);
                statusUpdate!.Status.Board.Project.Id.Should().Be(project.Id);
                statusUpdate.NameExists.Should().BeTrue();
                break;
            case "status deletion":
                var statusDeletion = await statuses.GetStatusDeletionContextAsync(status.Id, "owner", default);
                statusDeletion!.Status.Id.Should().Be(status.Id);
                statusDeletion.HasTasks.Should().BeTrue();
                break;
            case "project access":
                var access = await new ProjectRepository(db, identity).GetProjectAccessAsync(project.Id, "member", default);
                access!.IsActive.Should().BeTrue();
                access.IsOwner.Should().BeFalse();
                break;
            case "user status":
                var userStatus = await users.GetUserStatusAsync("member", default);
                userStatus!.IsActive.Should().BeTrue();
                userStatus.IsAdmin.Should().BeTrue();
                break;
            case "bulk user status":
                var userStatuses = await users.GetExistingUsersStatusAsync(["member", "missing"], default);
                userStatuses.Should().ContainSingle().Which.IsAdmin.Should().BeTrue();
                break;
            case "task assignee":
                var assignee = await users.GetTaskAssigneeAsync("member", default);
                assignee!.DisplayName.Should().Be("Member");
                assignee.UserName.Should().Be("member");
                assignee.IsActive.Should().BeTrue();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }

        counter.Count.Should().Be(1);
    }

    private sealed class CurrentUser : ICurrentUser
    {
        public string UserId => "owner";
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
