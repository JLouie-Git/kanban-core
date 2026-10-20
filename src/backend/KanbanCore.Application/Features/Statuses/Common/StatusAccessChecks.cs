using System.Diagnostics.CodeAnalysis;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Features.Statuses.Common
{
    internal static class StatusAccessChecks
    {
        public static void EnsureStatusInActiveBoard([NotNull] Status? status, Guid boardId)
        {
            if (status is null || status.BoardId != boardId)
                throw new NotFoundException("Status not found.");

            EnsureActiveBoard(status.Board);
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
