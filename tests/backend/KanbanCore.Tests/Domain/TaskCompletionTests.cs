using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Tests.Domain;

public sealed class TaskCompletionTests
{
    [Fact]
    public void SameTerminalOutcome_ShouldPreserveUnknownHistoricalTimestampWhileInactive()
    {
        var status = new Status(Guid.NewGuid(), "Historical", StatusOutcome.Completed);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Task", 1, DateTime.UtcNow);
        task.SetActiveState(false);
        task.ApplyStatusOutcome(status, StatusOutcome.Completed);
        task.FinishedAt.Should().BeNull();
    }

    [Theory]
    [InlineData(StatusOutcome.Completed)]
    [InlineData(StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Rejected)]
    public void Reactivation_ShouldInitializeMissingTerminalTimestampAndPreserveItOnLaterSaves(StatusOutcome outcome)
    {
        var status = new Status(Guid.NewGuid(), "Terminal", outcome);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Legacy inactive task", 1, DateTime.UtcNow);
        task.SetActiveState(false);
        task.ApplyStatusOutcome(status, outcome);
        task.FinishedAt.Should().BeNull();

        var beforeReactivation = DateTime.UtcNow;
        task.SetActiveState(true);
        task.ApplyStatusOutcome(status, outcome);

        task.FinishedAt.Should().BeOnOrAfter(beforeReactivation);
        task.FinishedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        var finishedAt = task.FinishedAt;
        var updatedAt = task.UpdatedAt;
        task.ApplyStatusOutcome(status, outcome);
        task.FinishedAt.Should().Be(finishedAt);
        task.UpdatedAt.Should().Be(updatedAt);
    }

    public static IEnumerable<object[]> OutcomeTransitions =>
        from previous in Enum.GetValues<StatusOutcome>()
        from next in Enum.GetValues<StatusOutcome>()
        select new object[] { previous, next };

    [Theory]
    [MemberData(nameof(OutcomeTransitions))]
    public void FinishedAt_ShouldFollowOutcomeTransitions(StatusOutcome previous, StatusOutcome next)
    {
        var board = new Board(Guid.NewGuid(), "Board");
        var first = board.AddStatus("First", previous);
        var second = board.AddStatus("Second", next);
        var task = new TaskItem(board.Id, Guid.NewGuid(), first.Id, "Task", 1, DateTime.UtcNow);
        task.ApplyStatusOutcome(first, StatusOutcome.None);
        var original = task.FinishedAt;
        var beforeTransition = DateTime.UtcNow;

        task.Move(task.ColumnId, second.Id, task.Order);
        task.ApplyStatusOutcome(second, previous);

        if (!next.IsTerminal()) {
            task.FinishedAt.Should().BeNull();
        } else if (previous == next) {
            task.FinishedAt.Should().Be(original);
        } else {
            task.FinishedAt.Should().BeOnOrAfter(beforeTransition);
            task.FinishedAt.Should().NotBe(original);
        }
        if (task.FinishedAt.HasValue)
            task.FinishedAt.Value.Kind.Should().Be(DateTimeKind.Utc);

        var finishedAt = task.FinishedAt;
        var updatedAt = task.UpdatedAt;
        task.ApplyStatusOutcome(second, next);
        task.FinishedAt.Should().Be(finishedAt);
        task.UpdatedAt.Should().Be(updatedAt);
    }

    [Theory]
    [InlineData(StatusOutcome.None)]
    [InlineData(StatusOutcome.Completed)]
    [InlineData(StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Rejected)]
    public void StatusOutcomeChanges_ShouldUseSameTransitionRules(StatusOutcome next)
    {
        var status = new Status(Guid.NewGuid(), "Status", StatusOutcome.Completed);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Task", 1, DateTime.UtcNow);
        task.ApplyStatusOutcome(status, StatusOutcome.None);
        var original = task.FinishedAt;
        var beforeChange = DateTime.UtcNow;
        status.SetOutcome(next);
        task.ApplyStatusOutcome(status, StatusOutcome.Completed);
        if (next == StatusOutcome.None)
            task.FinishedAt.Should().BeNull();
        else if (next == StatusOutcome.Completed)
            task.FinishedAt.Should().Be(original);
        else
            task.FinishedAt.Should().BeOnOrAfter(beforeChange);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Status_ShouldRejectUndefinedOutcomes(int value)
    {
        var create = () => new Status(Guid.NewGuid(), "Invalid", (StatusOutcome)value);
        create.Should().Throw<ArgumentException>();
        var status = new Status(Guid.NewGuid(), "Valid");
        var update = () => status.SetOutcome((StatusOutcome)value);
        update.Should().Throw<ArgumentException>();
        status.Outcome.Should().Be(StatusOutcome.None);
    }

    [Fact]
    public void Outcome_ShouldRejectAnUnassignedStatus()
    {
        var status = new Status(Guid.NewGuid(), "Done", StatusOutcome.Completed);
        var task = new TaskItem(status.BoardId, Guid.NewGuid(), status.Id, "Task", 1, DateTime.UtcNow);
        var other = new Status(status.BoardId, "Other", StatusOutcome.Rejected);
        var apply = () => task.ApplyStatusOutcome(other, StatusOutcome.None);
        apply.Should().Throw<ArgumentException>();
        task.FinishedAt.Should().BeNull();
    }

    [Fact]
    public void BoardFinishedState_ShouldRequireActiveTasksAndIgnoreInactiveTasks()
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.GetStatus().Should().Be(BoardStatus.Pending);
        foreach (var outcome in new[] { StatusOutcome.Completed, StatusOutcome.Cancelled, StatusOutcome.Rejected }) {
            var status = board.AddStatus(outcome.ToString(), outcome);
            var task = new TaskItem(board.Id, Guid.NewGuid(), status.Id, outcome.ToString(), 1, DateTime.UtcNow);
            typeof(TaskItem).GetProperty(nameof(TaskItem.Status))!.SetValue(task, status);
            board.TaskItems.Add(task);
        }
        board.GetStatus().Should().Be(BoardStatus.Finished);
        var open = board.AddStatus("Open");
        var nonterminal = new TaskItem(board.Id, Guid.NewGuid(), open.Id, "Open", 1, DateTime.UtcNow);
        typeof(TaskItem).GetProperty(nameof(TaskItem.Status))!.SetValue(nonterminal, open);
        board.TaskItems.Add(nonterminal);
        board.GetStatus().Should().Be(BoardStatus.Pending);
        nonterminal.SetActiveState(false);
        board.GetStatus().Should().Be(BoardStatus.Finished);
        foreach (var task in board.TaskItems)
            task.SetActiveState(false);
        board.GetStatus().Should().Be(BoardStatus.Pending);
    }
}
