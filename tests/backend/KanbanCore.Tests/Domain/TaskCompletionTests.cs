using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Tests.Domain;

public sealed class TaskCompletionTests
{
    [Fact]
    public void CompletionTransitions_ShouldSetPreserveClearAndRestartUtcTimestamp()
    {
        var board = new Board(Guid.NewGuid(), "Board");
        var open = board.AddStatus("Open");
        var done = board.AddStatus("Done", isCompleted: true);
        var verified = board.AddStatus("Verified", isCompleted: true);
        var task = new TaskItem(board.Id, Guid.NewGuid(), open.Id, "Task", 1, DateTime.UtcNow);

        task.ApplyStatusCompletion(open);
        task.CompletedAt.Should().BeNull();
        task.UpdateDetails(task.Title, null, null, done.Id, task.DueDate);
        task.ApplyStatusCompletion(done);
        var originalCompletion = task.CompletedAt;
        originalCompletion.Should().NotBeNull();
        originalCompletion!.Value.Kind.Should().Be(DateTimeKind.Utc);
        task.UpdateDetails(task.Title, null, null, verified.Id, task.DueDate);
        task.ApplyStatusCompletion(verified);
        task.CompletedAt.Should().Be(originalCompletion);
        task.ApplyStatusCompletion(verified);
        task.CompletedAt.Should().Be(originalCompletion);
        task.UpdateDetails(task.Title, null, null, open.Id, task.DueDate);
        task.ApplyStatusCompletion(open);
        task.CompletedAt.Should().BeNull();
        open.SetCompletionState(true);
        task.ApplyStatusCompletion(open);
        task.CompletedAt.Should().BeOnOrAfter(originalCompletion.Value);
        open.SetCompletionState(false);
        task.ApplyStatusCompletion(open);
        task.CompletedAt.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Completion_ShouldPreserveTimestamps_WhenAppliedRepeatedly(bool isCompleted)
    {
        var status = new Status(Guid.NewGuid(), "Status", isCompleted);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Task", 1, DateTime.UtcNow);
        task.ApplyStatusCompletion(status);
        var completedAt = task.CompletedAt;
        var updatedAt = task.UpdatedAt;

        task.ApplyStatusCompletion(status);

        task.CompletedAt.Should().Be(completedAt);
        task.UpdatedAt.Should().Be(updatedAt);
    }

    [Fact]
    public void Completion_ShouldRejectStatusFromAnotherTaskOrBoard()
    {
        var status = new Status(Guid.NewGuid(), "Done", true);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Task", 1, DateTime.UtcNow);
        var otherStatus = new Status(status.BoardId, "Other", true);
        var apply = () => task.ApplyStatusCompletion(otherStatus);
        apply.Should().Throw<ArgumentException>();
        task.CompletedAt.Should().BeNull();
    }

    [Fact]
    public void BoardCompletion_ShouldRequireActiveTasksAndIgnoreInactiveTasks()
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.GetStatus().Should().Be(BoardStatus.Pending);
        var done = board.AddStatus("Done", true);
        var task = new TaskItem(board.Id, Guid.NewGuid(), done.Id, "Task", 1, DateTime.UtcNow);
        // Navigation is populated by persistence when the board is read.
        typeof(TaskItem).GetProperty(nameof(TaskItem.Status))!.SetValue(task, done);
        board.TaskItems.Add(task);
        board.GetStatus().Should().Be(BoardStatus.Completed);
        done.SetCompletionState(false);
        board.GetStatus().Should().Be(BoardStatus.Pending);
        done.SetCompletionState(true);
        task.SetActiveState(false);
        board.GetStatus().Should().Be(BoardStatus.Pending);
    }
}
