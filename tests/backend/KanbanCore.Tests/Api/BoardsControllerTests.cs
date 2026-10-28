using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.Deactivate;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Boards.Reactivate;
using KanbanCore.Application.Features.Boards.Update;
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
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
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
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            boardRepository.Setup(x => x.GetBoardsForUserAsync(project.Id, OwnerId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<BoardListItemReadModel>(
                    new List<BoardListItemReadModel>
                    {
                        new(
                            board.Id,
                            board.Name,
                            board.StartDate,
                            board.EndDate,
                            board.IsActive,
                            2)
                    },
                    1,
                    20,
                    1,
                    1));

            var handler = new GetBoardsHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetList(project.Id, new PaginationRequest(), handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<PagedResponse<GetBoardListItemResponse>>().Subject;
            response.Items.Should().ContainSingle();
            response.Items[0].Id.Should().Be(board.Id);
            response.Items[0].Name.Should().Be("Board");
            response.Items[0].TaskCount.Should().Be(2);
            response.TotalCount.Should().Be(1);
        }

        [Fact]
        public async Task GetProjectList_ShouldReturnOk_WhenHandlerReturnsProjectBoardList()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            boardRepository.Setup(x => x.GetProjectBoardListForUserAsync(project.Id, OwnerId, 1, 20, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectBoardListItemReadModel>(
                    new List<ProjectBoardListItemReadModel>
                    {
                        new(
                            board.Id,
                            board.Name,
                            board.StartDate,
                            board.EndDate,
                            board.IsActive,
                            2)
                    },
                    1,
                    20,
                    1,
                    1));

            var handler = new GetProjectBoardsHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetProjectList(project.Id, new PaginationRequest(), handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<PagedResponse<GetProjectBoardListItemResponse>>().Subject;
            response.Items.Should().ContainSingle();
            response.Items[0].Id.Should().Be(board.Id);
            response.Items[0].Name.Should().Be("Board");
            response.Items[0].TaskCount.Should().Be(2);
            response.TotalCount.Should().Be(1);
        }

        [Fact]
        public async Task GetDetails_ShouldReturnOk_WhenHandlerReturnsBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(project.Id, board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardDetailsReadModel(
                    board.Id, board.ProjectId, board.Name, board.Description, board.StartDate, board.EndDate,
                    board.IsActive, board.CreatedAt, board.UpdatedAt, board.DeactivatedAt, board.Version));

            var handler = new GetBoardDetailsHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetDetails(project.Id, board.Id, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<GetBoardDetailsResponse>().Subject;
            response.Id.Should().Be(board.Id);
            response.ProjectId.Should().Be(project.Id);
            response.Name.Should().Be("Board");
        }

        [Fact]
        public async Task GetDrawerDetails_ShouldReturnOk_WhenHandlerReturnsDrawerDetails()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", "Drawer details", DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            boardRepository.Setup(x => x.GetBoardDrawerDetailsForUserAsync(project.Id, board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardDrawerDetailsReadModel(
                    board.Id,
                    board.Name,
                    board.Description,
                    board.StartDate,
                    board.EndDate,
                    board.IsActive,
                    board.CreatedAt,
                    board.UpdatedAt,
                    board.Version));

            var handler = new GetBoardDrawerDetailsHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetDrawerDetails(project.Id, board.Id, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<GetBoardDrawerDetailsResponse>().Subject;
            response.Id.Should().Be(board.Id);
            response.Name.Should().Be("Board");
            response.Description.Should().Be("Drawer details");
        }

        [Fact]
        public async Task GetWorkspaceSummary_ShouldReturnOk_WhenHandlerReturnsBoardSummary()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.CanAccessProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            projectRepository.Setup(x => x.IsProjectOwnerAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            boardRepository.Setup(x => x.GetBoardWorkspaceSummaryForUserAsync(project.Id, board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardWorkspaceSummaryReadModel(
                    board.Id,
                    project.Id,
                    board.Name,
                    board.StartDate,
                    board.EndDate,
                    false,
                    board.IsActive));

            var handler = new GetBoardWorkspaceSummaryHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object);
            var controller = new BoardsController();

            var result = await controller.GetWorkspaceSummary(project.Id, board.Id, handler, CancellationToken.None);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var response = okResult.Value.Should().BeOfType<GetBoardWorkspaceSummaryResponse>().Subject;
            response.Id.Should().Be(board.Id);
            response.ProjectId.Should().Be(project.Id);
            response.Name.Should().Be("Board");
            response.IsOwner.Should().BeTrue();
            response.IsActiveMember.Should().BeFalse();
            response.IsProjectActive.Should().BeTrue();
        }

        [Fact]
        public async Task Update_ShouldReturnNoContent_WhenHandlerUpdatesBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", null, DateTime.UtcNow.Date, null);
            var request = new UpdateBoardRequest("Updated Board", null, board.StartDate, board.EndDate, 1);

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Updated Board", board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new UpdateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
            var controller = new BoardsController();

            var result = await controller.Update(project.Id, board.Id, handler, request, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Deactivate_ShouldReturnNoContent_WhenHandlerDeactivatesBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            const uint version = 3;

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new DeactivateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
            var controller = new BoardsController();

            var result = await controller.Deactivate(project.Id, board.Id, version, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            board.IsActive.Should().BeFalse();
            board.DeactivatedAt.Should().NotBeNull();
            boardRepository.Verify(x => x.SetOriginalXmin(board, version), Times.Once);
            boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Deactivate_ShouldThrow_WhenVersionIsMissing()
        {
            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();
            var handler = new DeactivateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
            var controller = new BoardsController();

            var act = async () => await controller.Deactivate(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                handler,
                CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Version is required*");
            boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Reactivate_ShouldReturnNoContent_WhenHandlerReactivatesBoard()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            board.Deactivate();
            const uint version = 4;

            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var handler = new ReactivateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
            var controller = new BoardsController();

            var result = await controller.Reactivate(project.Id, board.Id, version, handler, CancellationToken.None);

            result.Should().BeOfType<NoContentResult>();
            board.IsActive.Should().BeTrue();
            board.DeactivatedAt.Should().BeNull();
            boardRepository.Verify(x => x.SetOriginalXmin(board, version), Times.Once);
            boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Reactivate_ShouldThrow_WhenVersionIsMissing()
        {
            var boardRepository = new Mock<IBoardRepository>();
            var projectRepository = new Mock<IProjectRepository>();
            var currentUser = new Mock<ICurrentUser>();
            var handler = new ReactivateBoardHandler(
                boardRepository.Object,
                projectRepository.Object,
                currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
            var controller = new BoardsController();

            var act = async () => await controller.Reactivate(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                handler,
                CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Version is required*");
            boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public void Reactivate_ShouldUsePatchReactivateRoute()
        {
            var method = typeof(BoardsController).GetMethod(nameof(BoardsController.Reactivate));

            var route = method!.GetCustomAttributes(typeof(HttpPatchAttribute), true)
                .Cast<HttpPatchAttribute>()
                .Single();

            route.Template.Should().Be("{boardId:guid}/reactivate");
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(BoardsController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }
    }
}
