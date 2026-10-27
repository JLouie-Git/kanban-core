using System.Reflection;
using KanbanCore.Tests.Common;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application
{
    public class UpdateTaskHandlerTests
    {
        private sealed class TestCurrentUser : ICurrentUser
        {
            public string UserId => "user-id";
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldValidateRequiredTitle(string? title)
        {
            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(title, null, null, Guid.NewGuid(), DateTime.UtcNow, 1);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("Task title is required.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateTitleLength()
        {
            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(new string('A', 51), null, null, Guid.NewGuid(), DateTime.UtcNow, 1);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("Task title must be at most 50 characters.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateDueDate()
        {
            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest("Task", null, null, Guid.NewGuid(), null, 1);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate is required.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectNonUtcDueDate()
        {
            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var dueDate = new DateTime(2026, 05, 01, 1, 30, 0, DateTimeKind.Unspecified);
            var request = new UpdateTaskRequest("Task", null, null, Guid.NewGuid(), dueDate, 1);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate must be UTC.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldUpdateTaskAndSetConcurrencyVersion()
        {
            var columnId = Guid.NewGuid();
            var openStatusId = Guid.NewGuid();
            var readyStatusId = Guid.NewGuid();
            var assigneeUserId = "assignee-id";
            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(1).AddMinutes(30);
            var task = CreateTaskContext(columnId, openStatusId, readyStatusId, assigneeUserId);
            var originalUpdatedAt = task.UpdatedAt;

            var userService = new Mock<IUserService>();
            userService.Setup(service => service.GetUserDetailsAsync(assigneeUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new UserDetailsDto(assigneeUserId, null, "assignee", "Assignee", default, default, null, true));

            userService
                .Setup(service => service.GetUserStatusAsync(assigneeUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(assigneeUserId, true, true));

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, readyStatusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Updated", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            repository
                .Setup(repo => repo.ActiveProjectMemberExistsAsync(task.Board.ProjectId, assigneeUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(
                "  Updated  ",
                "  Description  ",
                $"  {assigneeUserId}  ",
                readyStatusId,
                dueDate,
                7);

            await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            task.Title.Should().Be("Updated");
            task.NormalizedTitle.Should().Be("UPDATED");
            task.Description.Should().Be("Description");
            task.AssigneeUserId.Should().Be(assigneeUserId);
            task.StatusId.Should().Be(readyStatusId);
            task.DueDate.Should().Be(dueDate);
            task.UpdatedAt.Should().BeAfter(originalUpdatedAt);
            repository.Verify(repo => repo.SetOriginalXmin(task, 7), Times.Once);
            repository.Verify(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectPastDueDate()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var task = CreateTaskContext(columnId, statusId, Guid.NewGuid());
            var dueDate = DateTime.UtcNow.Date.AddDays(-1);
            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, statusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Task", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest("Task", null, null, statusId, dueDate, 1);

            var act = async () => await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate cannot be earlier than today.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldAllowUnchangedPastDueDate()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var alternateStatusId = Guid.NewGuid();
            var task = CreateTaskContext(columnId, statusId, alternateStatusId);
            var pastDueDate = DateTime.UtcNow.Date.AddDays(-1);
            SetPrivateProperty(task, nameof(TaskItem.DueDate), pastDueDate);

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, alternateStatusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Updated", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            repository
                .Setup(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest("Updated", null, null, alternateStatusId, pastDueDate, 1);

            await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            task.Title.Should().Be("Updated");
            task.DueDate.Should().Be(pastDueDate);
            repository.Verify(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectNoOpUpdate()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var task = CreateTaskContext(columnId, statusId, Guid.NewGuid());

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, statusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Task", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(
                $"  {task.Title}  ",
                task.Description,
                task.AssigneeUserId,
                statusId,
                task.DueDate,
                7);

            var act = async () => await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<InvalidInputException>()
                .WithMessage("No changes detected.");
            repository.Verify(repo => repo.SetOriginalXmin(It.IsAny<TaskItem>(), It.IsAny<uint>()), Times.Never);
            repository.Verify(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectDuplicateTitle_CaseInsensitivePerBoard()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var task = CreateTaskContext(columnId, statusId, Guid.NewGuid());
            var duplicate = new TaskItem(task.BoardId, columnId, statusId, "Existing", 2, DateTime.UtcNow.AddDays(2));
            SetPrivateProperty(duplicate, nameof(TaskItem.Board), task.Board);
            task.Board.TaskItems.Add(duplicate);

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, statusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "existing", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(" existing ", null, null, statusId, DateTime.UtcNow.AddDays(3), 1);

            var act = async () => await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Task title already exists.");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectAssigneeWhoIsNotActiveProjectMember()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var task = CreateTaskContext(columnId, statusId, Guid.NewGuid());

            var userService = new Mock<IUserService>();
            userService
                .Setup(service => service.GetUserStatusAsync("outsider-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto("outsider-id", true, false));

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, statusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Task", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            repository
                .Setup(repo => repo.ActiveProjectMemberExistsAsync(task.Board.ProjectId, "outsider-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest("Task", null, "outsider-id", statusId, DateTime.UtcNow, 1);

            var act = async () => await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Assignee must be an active project member.");
        }

        [Fact]
        public async Task HandleAsync_ShouldPreserveUnchangedAssigneeWithoutRevalidatingMembership()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var assigneeUserId = "inactive-assignee-id";
            var task = CreateTaskContext(columnId, statusId, Guid.NewGuid(), assigneeUserId);
            SetPrivateProperty(task, nameof(TaskItem.AssigneeUserId), assigneeUserId);

            var userService = new Mock<IUserService>(MockBehavior.Strict);
            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetTaskForUpdateAsync(task.BoardId, task.Id, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            repository
                .Setup(repo => repo.StatusExistsForBoardAsync(task.BoardId, statusId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repository
                .Setup(repo => repo.TaskTitleExistsAsync(task.BoardId, "Updated", task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            repository
                .Setup(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IColumnRepository>(), Mock.Of<IStatusRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new UpdateTaskRequest(
                "Updated",
                task.Description,
                assigneeUserId,
                statusId,
                task.DueDate,
                7);

            await handler.HandleAsync(task.BoardId, task.Id, request, CancellationToken.None);

            task.Title.Should().Be("Updated");
            task.AssigneeUserId.Should().Be(assigneeUserId);
            userService.VerifyNoOtherCalls();
            repository.Verify(
                repo => repo.ActiveProjectMemberExistsAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
            repository.Verify(repo => repo.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        private static TaskItem CreateTaskContext(
            Guid columnId,
            Guid statusId,
            Guid alternateStatusId,
            string? assigneeUserId = null)
        {
            var project = new Project("Project", "Description", "user-id");
            if (assigneeUserId is not null)
                project.AddMember(assigneeUserId);

            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var alternateStatus = new Status(board.Id, "Ready");
            var task = new TaskItem(board.Id, columnId, statusId, "Task", 1, DateTime.UtcNow.Date.AddDays(1));

            SetPrivateProperty(board, nameof(Board.Project), project);
            SetPrivateProperty(column, nameof(Column.Id), columnId);
            SetPrivateProperty(status, nameof(Status.Id), statusId);
            SetPrivateProperty(alternateStatus, nameof(Status.Id), alternateStatusId);
            SetPrivateProperty(task, nameof(TaskItem.Board), board);

            board.Columns.Add(column);
            board.Statuses.Add(status);
            board.Statuses.Add(alternateStatus);
            board.TaskItems.Add(task);

            return task;
        }

        private static void SetPrivateProperty<T>(object target, string propertyName, T value)
        {
            var property = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            property!.SetValue(target, value);
        }
    }
}
