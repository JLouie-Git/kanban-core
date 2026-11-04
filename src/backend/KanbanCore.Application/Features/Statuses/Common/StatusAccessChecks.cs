using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.Boards.Common;

namespace KanbanCore.Application.Features.Statuses.Common
{
    internal static class StatusAccessChecks
    {
        public static void EnsureStatusExists<T>([NotNull] T? status)
        {
            if (status is null)
                throw new NotFoundException("Status not found.");
        }

        public static void EnsureStatusInActiveBoard([NotNull] Status? status, Guid boardId)
        {
            EnsureStatusExists(status);
            if (status.BoardId != boardId)
                throw new NotFoundException("Status not found.");

            EnsureActiveBoard(status.Board);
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
