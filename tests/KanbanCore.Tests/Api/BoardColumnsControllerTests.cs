using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Columns.Create;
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

            var handler = new CreateColumnHandler(boardRepository.Object, columnRepository.Object, currentUser.Object);
            var controller = new ColumnsController();

            var result = await controller.Create(board.Id, handler, new CreateColumnRequest("Backlog"), CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<CreateColumnResponse>().Subject;
            response.BoardId.Should().Be(board.Id);
            response.Name.Should().Be("Backlog");
            response.Order.Should().Be(1);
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
    }
}
