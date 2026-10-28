using KanbanCore.Tests.Common;
using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class ColumnsControllerTests
    {
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task GetList_ShouldReturnOk_WhenHandlerReturnsColumns()
        {
            var boardId = Guid.NewGuid();
            var boardReadAccessService = new Mock<IBoardReadAccessService>();
            var columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    OwnerId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            columnRepository.Setup(x => x.GetColumnsForBoardForUserAsync(boardId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ColumnListItemReadModel>
                {
                    new(Guid.NewGuid(), boardId, "Backlog", 1, 11),
                    new(Guid.NewGuid(), boardId, "Done", 2, 12)
                });

            var handler = new GetColumnsHandler(
                boardReadAccessService.Object,
                columnRepository.Object,
                currentUser.Object);
            var controller = new ColumnsController();

            var result = await controller.GetList(boardId, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeAssignableTo<IReadOnlyList<GetColumnListItemResponse>>().Subject;
            response.Select(x => x.Name).Should().Equal("Backlog", "Done");
            response.Select(x => x.Version).Should().Equal(11, 12);
        }

        [Fact]
        public async Task Create_ShouldReturnOk_WhenHandlerCreatesColumn()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);

            var boardRepository = new Mock<IBoardRepository>();
            var columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new CreateColumnHandler(boardRepository.Object, columnRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new ColumnsController();

            var result = await controller.Create(board.Id, handler, new CreateColumnRequest("Backlog"), CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<CreateColumnResponse>().Subject;
            response.BoardId.Should().Be(board.Id);
            response.Name.Should().Be("Backlog");
            response.Order.Should().Be(1);
            response.Version.Should().Be(0);
        }

        [Fact]
        public async Task Update_ShouldReturnNoContent_WhenHandlerUpdatesColumn()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            const uint version = 3;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(column, board);

            var columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            columnRepository.Setup(x => x.ColumnNameExistsAsync(board.Id, "Ready", column.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateColumnHandler(columnRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new ColumnsController();

            var result = await controller.Update(board.Id, column.Id, handler, new UpdateColumnRequest("Ready", version), CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            column.Name.Should().Be("Ready");
            columnRepository.Verify(x => x.SetOriginalXmin(column, version), Times.Once);
            columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Reorder_ShouldReturnNoContent_WhenHandlerReordersColumn()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            const uint version = 3;

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(column, board);

            var columnRepository = new Mock<IColumnRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            columnRepository.Setup(x => x.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(column);
            columnRepository.Setup(x => x.ReorderAsync(column, 2, version, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ColumnReorderResult?)null);

            var handler = new ReorderColumnHandler(columnRepository.Object, currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
            var controller = new ColumnsController();

            var result = await controller.Reorder(board.Id, column.Id, handler, new ReorderColumnRequest(2, version), CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            columnRepository.Verify(x => x.ReorderAsync(column, 2, version, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(ColumnsController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }

        [Fact]
        public void Controller_ShouldUseExpectedRoute()
        {
            var route = typeof(ColumnsController)
                .GetCustomAttributes(typeof(RouteAttribute), true)
                .Cast<RouteAttribute>()
                .Single();

            route.Template.Should().Be("api/boards/{boardId:guid}/columns");
        }

        [Fact]
        public void Update_ShouldUseColumnsRoute()
        {
            var method = typeof(ColumnsController).GetMethod(nameof(ColumnsController.Update));

            var route = method!.GetCustomAttributes(typeof(HttpPutAttribute), true)
                .Cast<HttpPutAttribute>()
                .Single();

            route.Template.Should().Be("{columnId:guid}");
        }

        [Fact]
        public void Reorder_ShouldUseColumnOrderRoute()
        {
            var method = typeof(ColumnsController).GetMethod(nameof(ColumnsController.Reorder));

            var route = method!.GetCustomAttributes(typeof(HttpPatchAttribute), true)
                .Cast<HttpPatchAttribute>()
                .Single();

            route.Template.Should().Be("{columnId:guid}/order");
        }
    }
}
