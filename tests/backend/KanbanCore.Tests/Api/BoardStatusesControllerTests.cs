using KanbanCore.Tests.Common;
using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class BoardStatusesControllerTests
    {
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task GetList_ShouldReturnOk_WhenHandlerReturnsStatuses()
        {
            var boardId = Guid.NewGuid();
            var boardReadAccessService = new Mock<IBoardReadAccessService>();
            var statusRepository = new Mock<IStatusRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    OwnerId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            statusRepository.Setup(x => x.GetStatusesForBoardForUserAsync(boardId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<StatusListItemReadModel>
                {
                    new(Guid.NewGuid(), boardId, "Blocked", 11, true, StatusOutcome.None, 2),
                    new(Guid.NewGuid(), boardId, "Open", 12, true, StatusOutcome.None, 5)
                });

            var handler = new GetStatusesHandler(
                boardReadAccessService.Object,
                statusRepository.Object,
                currentUser.Object);
            var controller = new StatusesController();

            var result = await controller.GetList(boardId, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeAssignableTo<IReadOnlyList<GetStatusListItemResponse>>().Subject;
            response.Select(x => x.Name).Should().Equal("Blocked", "Open");
            response.Select(x => x.Version).Should().Equal(11, 12);
            response.Select(x => x.Order).Should().Equal(2, 5);
        }

        [Fact]
        public async Task Update_ShouldReturnNoContent_WhenHandlerUpdatesStatus()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");
            const uint version = 3;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(status, board);

            var statusRepository = new Mock<IStatusRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            statusRepository.Setup(x => x.StatusNameExistsAsync(board.Id, "Ready", status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateStatusHandler(statusRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<ITaskRepository>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new StatusesController();

            var result = await controller.Update(board.Id, status.Id, handler, new UpdateStatusRequest("Ready", version), CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            status.Name.Should().Be("Ready");
            statusRepository.Verify(x => x.SetOriginalXmin(status, version), Times.Once);
            statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Create_ShouldReturnOk_WhenHandlerCreatesStatus()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);

            var boardRepository = new Mock<IBoardRepository>();
            var statusRepository = new Mock<IStatusRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            statusRepository.Setup(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new CreateStatusHandler(boardRepository.Object, statusRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new StatusesController();

            var result = await controller.Create(board.Id, handler, new CreateStatusRequest("Open"), CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<CreateStatusResponse>().Subject;
            response.BoardId.Should().Be(board.Id);
            response.Name.Should().Be("Open");
            response.Version.Should().Be(0);
        }

        [Fact]
        public async Task Delete_ShouldReturnNoContent_WhenHandlerDeletesStatus()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");
            status.SetActiveState(false);
            const uint version = 3;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(status, board);

            var statusRepository = new Mock<IStatusRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            statusRepository.Setup(x => x.StatusHasTasksAsync(board.Id, status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new DeleteStatusHandler(statusRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new StatusesController();

            var result = await controller.Delete(board.Id, status.Id, version, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            statusRepository.Verify(x => x.Remove(status), Times.Once);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(StatusesController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }

        [Fact]
        public void Controller_ShouldUseExpectedRoute()
        {
            var route = typeof(StatusesController)
                .GetCustomAttributes(typeof(RouteAttribute), true)
                .Cast<RouteAttribute>()
                .Single();

            route.Template.Should().Be("api/boards/{boardId:guid}/statuses");
        }

        [Fact]
        public void Update_ShouldUseTopLevelStatusRoute()
        {
            var method = typeof(StatusesController).GetMethod(nameof(StatusesController.Update));

            var route = method!.GetCustomAttributes(typeof(HttpPutAttribute), true)
                .Cast<HttpPutAttribute>()
                .Single();

            route.Template.Should().Be("{statusId:guid}");
        }

        [Fact]
        public void Delete_ShouldUseTopLevelStatusRoute()
        {
            var method = typeof(StatusesController).GetMethod(nameof(StatusesController.Delete));

            var route = method!.GetCustomAttributes(typeof(HttpDeleteAttribute), true)
                .Cast<HttpDeleteAttribute>()
                .Single();

            route.Template.Should().Be("{statusId:guid}");
        }
    }
}
