using KanbanCore.Tests.Common;
using KanbanCore.Domain.Enums;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using System.Reflection;
using Moq;

namespace KanbanCore.Tests.Application
{
    public class CreateTaskHandlerTests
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
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(Guid.NewGuid(), title, null, null, 1, Guid.NewGuid(), DateTime.UtcNow);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("Task title is required.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateTitleLength()
        {
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(Guid.NewGuid(), new string('A', 51), null, null, 1, Guid.NewGuid(), DateTime.UtcNow);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("Task title must be at most 50 characters.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateOrder()
        {
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(Guid.NewGuid(), "Task", null, null, 0, Guid.NewGuid(), DateTime.UtcNow);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("Task order must be greater than or equal to 1.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateDueDate()
        {
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(Guid.NewGuid(), "Task", null, null, 1, Guid.NewGuid(), null);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate is required.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectNonUtcDueDate()
        {
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var dueDate = new DateTime(2026, 05, 01, 1, 30, 0, DateTimeKind.Unspecified);
            var request = new CreateTaskRequest(Guid.NewGuid(), "Task", null, null, 1, Guid.NewGuid(), dueDate);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate must be UTC.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldTrimTitleAndDescriptionAndKeepUtcDueDate()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var assigneeUserId = "assignee-id";
            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(1).AddMinutes(30);
            var board = CreateBoardContext(columnId, statusId, assigneeUserId);

            var userService = new Mock<IUserService>();
            userService
                .Setup(service => service.GetUserStatusAsync(assigneeUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(assigneeUserId, true, true));
            userService
                .Setup(service => service.GetUserDetailsAsync(assigneeUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new UserDetailsDto(
                    assigneeUserId,
                    "assignee@example.test",
                    "assignee-user",
                    "Assignee Display",
                    DateTime.UtcNow,
                    DateTime.UtcNow,
                    null,
                    true));
            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetBoardForTaskCreateAsync(
                    board.Id,
                    columnId,
                    "user-id",
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            repository
                .Setup(repo => repo.AddAtOrderAsync(
                    It.Is<TaskItem>(task =>
                        task.BoardId == board.Id &&
                        task.ColumnId == columnId &&
                        task.StatusId == statusId &&
                        task.Title == "Task" &&
                        task.Description == "Description" &&
                        task.AssigneeUserId == assigneeUserId &&
                        task.Order == 1 &&
                        task.DueDate == dueDate),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(board.Statuses.Single(status => status.Id == statusId));

            var handler = new CreateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(columnId, "  Task  ", "  Description  ", "  assignee-id  ", 1, statusId, dueDate);

            var response = await handler.HandleAsync(board.Id, request, CancellationToken.None);

            response.Title.Should().Be("Task");
            response.Description.Should().Be("Description");
            response.AssigneeUserId.Should().Be(assigneeUserId);
            response.AssigneeDisplayName.Should().Be("Assignee Display");
            response.AssigneeUserName.Should().Be("assignee-user");
            response.DueDate.Should().Be(dueDate);
            userService.VerifyAll();
            repository.VerifyAll();
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectPastDueDate()
        {
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), Mock.Of<ITaskRepository>(), Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var dueDate = DateTime.UtcNow.Date.AddDays(-1);
            var request = new CreateTaskRequest(Guid.NewGuid(), "Task", null, null, 1, Guid.NewGuid(), dueDate);

            var act = async () => await handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("DueDate cannot be earlier than today.*");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectDuplicateTitle_CaseInsensitivePerBoard()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var board = CreateBoardContext(columnId, statusId);
            board.TaskItems.Add(new TaskItem(
                board.Id,
                columnId,
                statusId,
                "Existing",
                1,
                DateTime.UtcNow.AddDays(1)));

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetBoardForTaskCreateAsync(board.Id, columnId, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(columnId, " existing ", null, null, 2, statusId, DateTime.UtcNow.AddDays(2));

            var act = async () => await handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Task title already exists.");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectUnknownAssignee()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var board = CreateBoardContext(columnId, statusId);

            var userService = new Mock<IUserService>();
            userService
                .Setup(service => service.GetUserStatusAsync("missing-user", It.IsAny<CancellationToken>()))
                .ReturnsAsync((ExistingUserStatusDto?)null);

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetBoardForTaskCreateAsync(board.Id, columnId, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var handler = new CreateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(columnId, "Task", null, "missing-user", 1, statusId, DateTime.UtcNow);

            var act = async () => await handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<NotFoundException>()
                .WithMessage("Assignee not found.");
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectAssigneeWhoIsNotActiveProjectMember()
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var board = CreateBoardContext(columnId, statusId);

            var userService = new Mock<IUserService>();
            userService
                .Setup(service => service.GetUserStatusAsync("outsider-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto("outsider-id", true, false));

            var repository = new Mock<ITaskRepository>();
            repository
                .Setup(repo => repo.GetBoardForTaskCreateAsync(board.Id, columnId, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var handler = new CreateTaskHandler(new TestCurrentUser(), userService.Object, repository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var request = new CreateTaskRequest(columnId, "Task", null, "outsider-id", 1, statusId, DateTime.UtcNow);

            var act = async () => await handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Assignee must be an active project member.");
        }

        private static Board CreateBoardContext(Guid columnId, Guid statusId, string? assigneeUserId = null)
        {
            var project = new Project("Project", "Description", "user-id");
            if (assigneeUserId is not null)
                project.AddMember(assigneeUserId);

            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");

            SetPrivateProperty(board, nameof(Board.Project), project);
            SetPrivateProperty(column, nameof(Column.Id), columnId);
            SetPrivateProperty(status, nameof(Status.Id), statusId);

            board.Columns.Add(column);
            board.Statuses.Add(status);

            return board;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandleAsync_ShouldUseStatusResolvedDuringCreationForCompletionResponse(bool isCompleted)
        {
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var board = CreateBoardContext(columnId, statusId, null);
            board.Statuses.Single().SetOutcome(!isCompleted ? StatusOutcome.Completed : StatusOutcome.None);
            var assignedStatus = new Status(board.Id, "Open", isCompleted ? StatusOutcome.Completed : StatusOutcome.None);
            SetPrivateProperty(assignedStatus, nameof(Status.Id), statusId);
            var repository = new Mock<ITaskRepository>();
            repository.Setup(repo => repo.GetBoardForTaskCreateAsync(board.Id, columnId, "user-id", It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            repository.Setup(repo => repo.AddAtOrderAsync(It.IsAny<TaskItem>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(assignedStatus);
            var handler = new CreateTaskHandler(new TestCurrentUser(), Mock.Of<IUserService>(), repository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());

            var response = await handler.HandleAsync(board.Id,
                new CreateTaskRequest(columnId, "Task", null, null, 1, statusId, DateTime.UtcNow.AddDays(1)),
                CancellationToken.None);

            // The response flag comes from the transaction's status, independently of the
            // earlier validation snapshot and the timestamp populated by persistence.
            response.Outcome.Should().Be(isCompleted ? StatusOutcome.Completed : StatusOutcome.None);
        }

        private static void SetPrivateProperty<T>(object target, string propertyName, T value)
        {
            var property = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            property!.SetValue(target, value);
        }
    }
}
