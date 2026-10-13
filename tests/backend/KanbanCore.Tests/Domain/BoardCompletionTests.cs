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
        board.ReevaluateCompletion([isCompleted]);
        var completedAt = board.CompletedAt;

        board.Deactivate();
        board.CompletedAt.Should().Be(completedAt);
        board.Activate();
        board.CompletedAt.Should().Be(completedAt);
    }

    [Theory]
    [InlineData(new bool[0], false)]
    [InlineData(new[] { true }, true)]
    [InlineData(new[] { true, true }, true)]
    [InlineData(new[] { true, false }, false)]
    public void Completion_ShouldRequireAtLeastOneTaskAndAllCompleted(bool[] completionStates, bool expected)
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.ReevaluateCompletion(completionStates);
        board.CompletedAt.HasValue.Should().Be(expected);
        if (expected)
            board.CompletedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Completion_ShouldPreserveClearAndRestartTimestampWithoutChangingSchedule()
    {
        var dueDate = DateTime.UtcNow.Date.AddDays(-1);
        var board = new Board(Guid.NewGuid(), "Board", startDate: dueDate.AddDays(-1), endDate: dueDate);
        board.ReevaluateCompletion([true]);
        var firstCompletion = board.CompletedAt;
        var updatedAt = board.UpdatedAt;

        board.ReevaluateCompletion([true, true]);
        board.CompletedAt.Should().Be(firstCompletion);
        board.UpdatedAt.Should().Be(updatedAt);
        board.ReevaluateCompletion([true, false]);
        board.CompletedAt.Should().BeNull();
        board.ReevaluateCompletion([true]);
        board.CompletedAt.Should().BeAfter(firstCompletion!.Value);
        board.EndDate.Should().Be(dueDate);
        board.ReevaluateCompletion([]);
        board.CompletedAt.Should().BeNull();
    }
}
