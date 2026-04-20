using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class BoardsControllerTests
    {
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task Create_ShouldReturnOk_WhenHandlerCreatesBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var request = new CreateBoardRequest("Board", null, null, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Board", It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            boardRepository.Setup(x => x.AddAsync(It.IsAny<Board>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new CreateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.Create(project.Id, handler, request, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<CreateBoardResponse>().Subject;
            response.ProjectId.Should().Be(project.Id);
            response.Name.Should().Be("Board");
        }

        [Fact]
        public async Task GetList_ShouldReturnOk_WhenHandlerReturnsBoards()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectMemberRepository.Setup(x => x.IsProjectMember(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            boardRepository.Setup(x => x.GetBoardsForUserAsync(project.Id, OwnerId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    new List<BoardListItemReadModel>
                    {
                        new(
                            board.Id,
                            board.Name,
                            board.StartDate,
                            board.EndDate,
                            board.IsActive)
                    },
                    1,
                    20,
                    1,
                    1));

            var handler = new GetBoardsHandler(
                boardRepository.Object,
                projectMemberRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetList(project.Id, new PaginationRequest(), handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<PagedResponse<GetBoardListItemResponse>>().Subject;
            response.Items.Should().ContainSingle();
            response.Items[0].Id.Should().Be(board.Id);
            response.Items[0].Name.Should().Be("Board");
            response.TotalCount.Should().Be(1);
        }

        [Fact]
        public async Task GetDetails_ShouldReturnOk_WhenHandlerReturnsBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(project.Id, board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var handler = new GetBoardDetailsHandler(boardRepository.Object, currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetDetails(project.Id, board.Id, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<GetBoardDetailsResponse>().Subject;
            response.Id.Should().Be(board.Id);
            response.ProjectId.Should().Be(project.Id);
            response.Name.Should().Be("Board");
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(BoardsController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }
    }
}
