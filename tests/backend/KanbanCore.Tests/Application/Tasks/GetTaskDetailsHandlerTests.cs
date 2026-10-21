using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Tasks
{
    public class GetTaskDetailsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardReadAccessService> _boardReadAccessService;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<ITaskRepository> _taskRepository;
        private readonly GetTaskDetailsHandler _handler;

        public GetTaskDetailsHandlerTests()
        {
            _boardReadAccessService = new Mock<IBoardReadAccessService>();
            _currentUser = new Mock<ICurrentUser>();
            _taskRepository = new Mock<ITaskRepository>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);
            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    It.IsAny<Guid>(),
                    UserId,
                    "Task not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _handler = new GetTaskDetailsHandler(
                _boardReadAccessService.Object,
                _currentUser.Object,
                _taskRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnTaskDetails()
        {
            var boardId = Guid.NewGuid();
            var columnId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var dueDate = DateTime.UtcNow.Date.AddDays(3);
            var createdAt = DateTime.UtcNow.AddDays(-2);
            var updatedAt = DateTime.UtcNow.AddDays(-1);

            _taskRepository.Setup(x => x.GetDetailsForUserAsync(boardId, taskId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TaskDetailsReadModel(
                    taskId,
                    boardId,
                    columnId,
                    statusId,
                    "Plan launch",
                    "Prepare release plan.",
                    "member-1",
                    "Member Display",
                    "member-user",
                    1,
                    dueDate,
                    createdAt,
                    updatedAt,
                    7));

            var result = await _handler.HandleAsync(boardId, taskId, CancellationToken.None);

            result.Id.Should().Be(taskId);
            result.AssigneeDisplayName.Should().Be("Member Display");
            result.AssigneeUserName.Should().Be("member-user");
            result.Version.Should().Be(7);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var boardId = Guid.NewGuid();
            var taskId = Guid.NewGuid();

            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    UserId,
                    "Task not found.",
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = async () => await _handler.HandleAsync(boardId, taskId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _taskRepository.Verify(x => x.GetDetailsForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
