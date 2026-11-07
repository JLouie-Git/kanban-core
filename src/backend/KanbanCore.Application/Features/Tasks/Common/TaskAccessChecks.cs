using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Tasks.Common
{
    internal static class TaskAccessChecks
    {
        public static void EnsureTaskExists<T>([NotNull] T? task)
        {
            if (task is null)
                throw new NotFoundException("Task not found.");
        }

        public static void EnsureAssigneeExists([NotNull] TaskAssigneeReadModel? assignee)
        {
            if (assignee is null)
                throw new NotFoundException("Assignee not found.");
        }

        public static void EnsureTaskInActiveBoard([NotNull] TaskItem? task)
        {
            EnsureTaskExists(task);

            EnsureActiveBoard(task.Board);
        }

        public static void EnsureActiveBoard(Board board)
        {
            if (!board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");
        }
    }
}
