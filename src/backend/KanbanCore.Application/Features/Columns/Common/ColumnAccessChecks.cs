using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Columns.Common
{
    internal static class ColumnAccessChecks
    {
        public static void EnsureColumnInActiveBoard([NotNull] Column? column, Guid boardId)
        {
            if (column is null || column.BoardId != boardId)
                throw new NotFoundException("Column not found.");

            EnsureActiveBoard(column.Board);
        }

        public static void EnsureActiveBoard([NotNull] Board? board)
        {
            if (board is null)
                throw new NotFoundException("Board not found.");

            if (!board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");
        }
    }
}
