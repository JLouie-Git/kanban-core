using FluentAssertions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain;

public sealed class StatusOrderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Order_MustBePositive(int order)
    {
        var status = new Status(Guid.NewGuid(), "Open");
        var act = () => status.SetOrder(order);
        act.Should().Throw<ArgumentException>();
        status.Order.Should().Be(1);
    }

    [Fact]
    public void AddedStatuses_AppendToBoardOrder()
    {
        var board = new Board(Guid.NewGuid(), "Board");
        board.AddStatus("Zebra").Order.Should().Be(1);
        board.AddStatus("Alpha").Order.Should().Be(2);
    }
}
