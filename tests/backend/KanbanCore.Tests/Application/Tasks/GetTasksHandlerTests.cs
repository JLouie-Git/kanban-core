using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Tasks
{
    public class GetTasksHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardReadAccessService> _boardReadAccessService;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<ITaskRepository> _taskRepository;
        private readonly GetTasksHandler _handler;

        public GetTasksHandlerTests()
        {
            _boardReadAccessService = new Mock<IBoardReadAccessService>();
            _currentUser = new Mock<ICurrentUser>();
            _taskRepository = new Mock<ITaskRepository>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);
            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    It.IsAny<Guid>(),
                    UserId,
                    "Column not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _handler = new GetTasksHandler(
                _boardReadAccessService.Object,
                _currentUser.Object,
                _taskRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnTasksInRepositoryOrder()
        {
            var boardId = Guid.NewGuid();
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var firstTaskId = Guid.NewGuid();
            var secondTaskId = Guid.NewGuid();

            _taskRepository.Setup(x => x.GetTasksForColumnForUserAsync(boardId, columnId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<TaskListItemReadModel>
                {
                    new(firstTaskId, boardId, columnId, statusId, "Plan launch", null, null, null, 1, DateTime.UtcNow.Date.AddDays(1), 11),
                    new(secondTaskId, boardId, columnId, statusId, "Ship launch", "member-1", "Member Display", "member-user", 2, DateTime.UtcNow.Date, 12)
                });

            var result = await _handler.HandleAsync(boardId, columnId, CancellationToken.None);

            result.Select(task => task.Id).Should().Equal(firstTaskId, secondTaskId);
            result[1].AssigneeDisplayName.Should().Be("Member Display");
            result[1].AssigneeUserName.Should().Be("member-user");
            result.Select(task => task.Version).Should().Equal(11, 12);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var boardId = Guid.NewGuid();
            var columnId = Guid.NewGuid();

            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    UserId,
                    "Column not found.",
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = async () => await _handler.HandleAsync(boardId, columnId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _taskRepository.Verify(x => x.GetTasksForColumnForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
