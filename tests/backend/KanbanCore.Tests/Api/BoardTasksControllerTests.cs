using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class BoardTasksControllerTests
    {
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task UpdatePosition_ShouldReturnNoContent_WhenHandlerMovesTask()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var sourceColumn = new Column(board.Id, "Backlog", 1);
            var targetColumn = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, sourceColumn.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));
            const uint version = 3;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(task, board);

            var taskRepository = new Mock<ITaskRepository>();
            var columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            taskRepository.Setup(x => x.GetTaskForUpdateAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(task);
            taskRepository.Setup(x => x.GetWorkflowStateAsync(task.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new TaskWorkflowState(task.Id, task.Title, board.ProjectId, project.Name,
                    board.Id, board.Name, task.ColumnId, sourceColumn.Name, task.StatusId, status.Name,
                    status.Outcome, null, null));
            columnRepository.Setup(x => x.ColumnExistsForBoardAsync(board.Id, targetColumn.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            taskRepository.Setup(x => x.MoveToPositionAsync(task, targetColumn.Id, 2, version, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateTaskPositionHandler(currentUser.Object, columnRepository.Object, taskRepository.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new BoardTasksController();

            var result = await controller.UpdatePosition(
                board.Id,
                task.Id,
                handler,
                new UpdateTaskPositionRequest(targetColumn.Id, 2, version),
                CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            taskRepository.Verify(x => x.MoveToPositionAsync(task, targetColumn.Id, 2, version, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Delete_ShouldReturnNoContent_WhenHandlerDeletesTask()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));
            task.SetActiveState(false);
            const uint version = 5;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Board))!.SetValue(task, board);

            var taskRepository = new Mock<ITaskRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            taskRepository.Setup(x => x.GetTaskForDeletionAsync(board.Id, task.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDeletionContext(task, false, false));
            taskRepository.Setup(x => x.DeleteAndCompactAsync(task, version, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new DeleteTaskHandler(currentUser.Object, taskRepository.Object,
                Mock.Of<IBoardChangeNotifier>(), new TestKanbanUnitOfWork());
            var controller = new BoardTasksController();

            var result = await controller.Delete(
                board.Id,
                task.Id,
                version,
                handler,
                CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            taskRepository.Verify(x => x.DeleteAndCompactAsync(task, version, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(BoardTasksController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }

        [Fact]
        public void Controller_ShouldUseExpectedRoute()
        {
            var route = typeof(BoardTasksController)
                .GetCustomAttributes(typeof(RouteAttribute), true)
                .Cast<RouteAttribute>()
                .Single();

            route.Template.Should().Be("api/boards/{boardId:guid}/tasks");
        }

        [Fact]
        public void UpdatePosition_ShouldUseTaskPositionRoute()
        {
            var method = typeof(BoardTasksController).GetMethod(nameof(BoardTasksController.UpdatePosition));

            var route = method!.GetCustomAttributes(typeof(HttpPatchAttribute), true)
                .Cast<HttpPatchAttribute>()
                .Single();

            route.Template.Should().Be("{taskId:guid}/position");
        }

        [Fact]
        public void Delete_ShouldUseTaskRoute()
        {
            var method = typeof(BoardTasksController).GetMethod(nameof(BoardTasksController.Delete));

            var route = method!.GetCustomAttributes(typeof(HttpDeleteAttribute), true)
                .Cast<HttpDeleteAttribute>()
                .Single();

            route.Template.Should().Be("{taskId:guid}");
        }
    }
}
