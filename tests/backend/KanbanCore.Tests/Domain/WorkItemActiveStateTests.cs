using FluentAssertions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain
{
    public class WorkItemActiveStateTests
    {
        [Fact]
        public void ColumnsStatusesAndTasks_ShouldStartActive_AndSupportLifecycleChanges()
        {
            var boardId = Guid.NewGuid();
            var column = new Column(boardId, "Backlog", 1);
            var status = new Status(boardId, "Open");
            var task = new TaskItem(
                boardId,
                column.Id,
                status.Id,
                "Task",
                1,
                DateTime.UtcNow.AddDays(1));

            column.IsActive.Should().BeTrue();
            status.IsActive.Should().BeTrue();
            task.IsActive.Should().BeTrue();

            column.SetActiveState(false);
            status.SetActiveState(false);
            task.SetActiveState(false);

            column.IsActive.Should().BeFalse();
            status.IsActive.Should().BeFalse();
            task.IsActive.Should().BeFalse();

            column.SetActiveState(true);
            status.SetActiveState(true);
            task.SetActiveState(true);

            column.IsActive.Should().BeTrue();
            status.IsActive.Should().BeTrue();
            task.IsActive.Should().BeTrue();
        }
    }
}
