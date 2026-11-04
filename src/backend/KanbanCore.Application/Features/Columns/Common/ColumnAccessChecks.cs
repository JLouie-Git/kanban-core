using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Boards.Common;

namespace KanbanCore.Application.Features.Columns.Common
{
    internal static class ColumnAccessChecks
    {
        public static void EnsureColumnExists<T>([NotNull] T? column)
        {
            if (column is null)
                throw new NotFoundException("Column not found.");
        }

        public static void EnsureColumnInActiveBoard([NotNull] Column? column, Guid boardId)
        {
            EnsureColumnExists(column);
            if (column.BoardId != boardId)
                throw new NotFoundException("Column not found.");

            EnsureActiveBoard(column.Board);
        }

        public static void EnsureActiveBoard([NotNull] Board? board)
        {
            BoardAccessChecks.EnsureBoardExists(board);

            if (!board.Project.IsActive)
                throw new ConflictException("Project is inactive.");

            if (!board.IsActive)
                throw new ConflictException("Board is inactive.");
        }
    }
}
