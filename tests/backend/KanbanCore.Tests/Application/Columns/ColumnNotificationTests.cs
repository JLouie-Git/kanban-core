using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Columns.ActiveState;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.Delete;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Columns;

public sealed class ColumnNotificationTests
{
    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("deactivated")]
    [InlineData("restored")]
    [InlineData("deleted")]
    [InlineData("reordered")]
    public async Task SuccessfulMutation_PublishesOnlyAfterPersistence(string operation)
    {
        var context = new TestContext(operation);
        var committed = false;
        context.Persistence(() => { committed = true; return Task.CompletedTask; });
        context.Notifier.Setup(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), CancellationToken.None))
            .Callback<BoardColumnsChanged, CancellationToken>((notification, _) =>
            {
                committed.Should().BeTrue();
                notification.Should().Be(new BoardColumnsChanged(context.Project.Id, context.Board.Id,
                    operation == "deactivated" ? "deleted" : operation));
            }).Returns(Task.CompletedTask);

        await context.Mutate();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("deactivated")]
    [InlineData("restored")]
    [InlineData("deleted")]
    [InlineData("reordered")]
    public async Task FailedPersistence_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation);
        context.Persistence(() => Task.FromException(new ConcurrencyException("Concurrent change.")));

        await context.Mutate.Should().ThrowAsync<ConcurrencyException>();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("created", false)]
    [InlineData("updated", false)]
    [InlineData("deactivated", false)]
    [InlineData("restored", false)]
    [InlineData("deleted", false)]
    [InlineData("reordered", false)]
    [InlineData("created", true)]
    [InlineData("updated", true)]
    [InlineData("deactivated", true)]
    [InlineData("restored", true)]
    [InlineData("deleted", true)]
    [InlineData("reordered", true)]
    public async Task RejectedAccessOrInactiveBoard_DoesNotPublish(string operation, bool inactiveBoard)
    {
        var context = new TestContext(operation);
        if (inactiveBoard) context.Board.Deactivate();
        else
        {
            context.Boards.Setup(r => r.GetOwnedBoardWithColumnsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);
            context.Columns.Setup(r => r.GetOwnedColumnWithBoardAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Column?)null);
            context.Columns.Setup(r => r.GetColumnDeletionContextAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ColumnDeletionContext?)null);
            context.Columns.Setup(r => r.GetColumnUpdateContextAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ColumnUpdateContext?)null);
        }

        await context.Mutate.Should().ThrowAsync<ExpectedApplicationException>();

        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("created")]
    [InlineData("updated")]
    [InlineData("reordered")]
    public async Task InvalidInput_DoesNotPublish(string operation)
    {
        var context = new TestContext(operation, invalidInput: true);
        await context.Mutate.Should().ThrowAsync<ArgumentException>();
        context.Notifier.Verify(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class TestContext
    {
        public Mock<IColumnRepository> Columns { get; } = new();
        public Mock<IBoardRepository> Boards { get; } = new();
        public Mock<IBoardChangeNotifier> Notifier { get; } = new();
        public Project Project { get; } = new("Project", "Description", "owner");
        public Board Board { get; }
        public Column Column { get; }
        public Func<Task> Mutate { get; }

        public TestContext(string operation, bool invalidInput = false)
        {
            Board = new Board(Project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(Board, Project);
            Column = Board.AddColumn("Backlog");
            typeof(Column).GetProperty(nameof(Column.Board))!.SetValue(Column, Board);
            if (operation is "restored" or "deleted") Column.SetActiveState(false);
            var user = Mock.Of<ICurrentUser>(u => u.UserId == "owner");
            Boards.Setup(r => r.GetOwnedBoardWithColumnsAsync(Board.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Board);
            Columns.Setup(r => r.GetOwnedColumnWithBoardAsync(Column.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(Column);
            Columns.Setup(r => r.GetColumnDeletionContextAsync(Column.Id, "owner", It.IsAny<CancellationToken>())).ReturnsAsync(new ColumnDeletionContext(Column, false));
            Columns.Setup(r => r.GetColumnUpdateContextAsync(Column.Id, "owner", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ColumnUpdateContext(Column, false));
            Notifier.Setup(n => n.NotifyAsync(It.IsAny<BoardColumnsChanged>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Mutate = operation switch
            {
                "created" => async () => { await new CreateColumnHandler(Boards.Object, Columns.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, new CreateColumnRequest(invalidInput ? "" : "Ready"), CancellationToken.None); },
                "updated" => () => new UpdateColumnHandler(Columns.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Column.Id, new UpdateColumnRequest(invalidInput ? "" : "Ready", 1), CancellationToken.None),
                "deactivated" or "restored" => () => new UpdateColumnActiveStateHandler(Columns.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Column.Id, new UpdateColumnActiveStateRequest(operation == "restored", 1), CancellationToken.None),
                "deleted" => () => new DeleteColumnHandler(Columns.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Column.Id, 1, CancellationToken.None),
                "reordered" => () => new ReorderColumnHandler(Columns.Object, user, Notifier.Object, Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork())
                    .HandleAsync(Board.Id, Column.Id, new ReorderColumnRequest(invalidInput ? 0 : 2, 1), CancellationToken.None),
                _ => throw new ArgumentException("Unknown operation.")
            };
        }

        public void Persistence(Func<Task> save)
        {
            Columns.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(save);
            Columns.Setup(r => r.DeleteAndCompactAsync(Column, It.IsAny<uint>(), It.IsAny<CancellationToken>())).Returns(save);
            Columns.Setup(r => r.ReorderAsync(Column, It.IsAny<int>(), It.IsAny<uint>(), It.IsAny<CancellationToken>()))
                .Returns(async () => { await save(); return new ColumnReorderResult(1, 2, [], []); });
        }
    }
}
