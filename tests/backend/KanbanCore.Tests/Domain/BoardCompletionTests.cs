using KanbanCore.Domain.Enums;
using FluentAssertions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain;

public sealed class BoardCompletionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActivationChanges_ShouldPreserveCompletionTimestamp(bool isCompleted)
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.ReevaluateFinishedState([isCompleted ? StatusOutcome.Completed : StatusOutcome.None]);
        var finishedAt = board.FinishedAt;

        board.Deactivate();
        board.FinishedAt.Should().Be(finishedAt);
        board.Activate();
        board.FinishedAt.Should().Be(finishedAt);
    }

    [Theory]
    [InlineData(new StatusOutcome[0], false)]
    [InlineData(new[] { StatusOutcome.Rejected }, true)]
    [InlineData(new[] { StatusOutcome.Completed, StatusOutcome.Cancelled, StatusOutcome.Rejected }, true)]
    [InlineData(new[] { StatusOutcome.Completed, StatusOutcome.None }, false)]
    public void Completion_ShouldRequireAtLeastOneTaskAndAllCompleted(StatusOutcome[] completionStates, bool expected)
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.ReevaluateFinishedState(completionStates);
        board.FinishedAt.HasValue.Should().Be(expected);
        if (expected)
            board.FinishedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Completion_ShouldPreserveClearAndRestartTimestampWithoutChangingSchedule()
    {
        var dueDate = DateTime.UtcNow.Date.AddDays(-1);
        var board = new Board(Guid.NewGuid(), "Board", startDate: dueDate.AddDays(-1), endDate: dueDate);
        board.ReevaluateFinishedState([StatusOutcome.Completed]);
        var firstCompletion = board.FinishedAt;
        var updatedAt = board.UpdatedAt;

        board.ReevaluateFinishedState([StatusOutcome.Completed, StatusOutcome.Cancelled]);
        board.FinishedAt.Should().Be(firstCompletion);
        board.UpdatedAt.Should().Be(updatedAt);
        board.ReevaluateFinishedState([StatusOutcome.Completed, StatusOutcome.None]);
        board.FinishedAt.Should().BeNull();
        board.ReevaluateFinishedState([StatusOutcome.Completed]);
        board.FinishedAt.Should().BeAfter(firstCompletion!.Value);
        board.EndDate.Should().Be(dueDate);
        board.ReevaluateFinishedState([]);
        board.FinishedAt.Should().BeNull();
    }
}
