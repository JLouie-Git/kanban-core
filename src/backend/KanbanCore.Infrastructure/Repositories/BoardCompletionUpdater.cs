using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Repositories;

internal static class BoardCompletionUpdater
{
    public static void DetachChanges(KanbanDbContext db)
    {
        var boardEntry = db.ChangeTracker.Entries<Board>()
            .FirstOrDefault(entry => entry.State == EntityState.Modified && entry.Property(board => board.CompletedAt).IsModified);

        if (boardEntry is not null)
            boardEntry.State = EntityState.Detached;
    }

    public static async Task ApplyAsync(KanbanDbContext db, Guid boardId, CancellationToken ct)
    {
        var changedTasks = db.ChangeTracker.Entries<TaskItem>()
            .Where(entry => entry.Entity.BoardId == boardId &&
                (entry.State is EntityState.Added or EntityState.Deleted ||
                    (entry.State == EntityState.Modified &&
                        (entry.Property(task => task.StatusId).IsModified ||
                         entry.Property(task => task.IsActive).IsModified ||
                         entry.Property(task => task.CompletedAt).IsModified))))
            .ToList();

        var changedStatus = db.ChangeTracker.Entries<Status>()
            .FirstOrDefault(entry => entry.Entity.BoardId == boardId &&
                entry.State == EntityState.Modified && entry.Property(status => status.IsCompleted).IsModified)
            ?.Entity;

        if (changedTasks.Count == 0 && changedStatus is null)
            return;

        // Serialize completion evaluation across task and status writes on this board.
        // Status locks are acquired by the repositories before acquiring this lock.
        var query = db.Database.IsRelational()
            ? db.Boards.FromSqlInterpolated($"SELECT *, xmin FROM \"Boards\" WHERE \"Id\" = {boardId} FOR UPDATE")
            : db.Boards.Where(board => board.Id == boardId);
        var persistedBoard = await query.AsNoTracking().SingleAsync(ct);
        var boardEntry = db.ChangeTracker.Entries<Board>().SingleOrDefault(entry => entry.Entity.Id == boardId);
        if (boardEntry is null)
            boardEntry = db.Attach(persistedBoard);
        else {
            boardEntry.Property(board => board.CompletedAt).CurrentValue = persistedBoard.CompletedAt;
            boardEntry.Property(board => board.CompletedAt).OriginalValue = persistedBoard.CompletedAt;
            boardEntry.Property(board => board.Version).CurrentValue = persistedBoard.Version;
            boardEntry.Property(board => board.Version).OriginalValue = persistedBoard.Version;
        }

        var statuses = await db.Statuses.AsNoTracking().Where(status => status.BoardId == boardId)
            .Select(status => new { status.Id, status.IsCompleted })
            .ToDictionaryAsync(status => status.Id, status => status.IsCompleted, ct);

        if (changedStatus is not null)
            statuses[changedStatus.Id] = changedStatus.IsCompleted;

        var activeTasks = await db.TaskItems.AsNoTracking()
            .Where(task => task.BoardId == boardId && task.IsActive)
            .Select(task => new { task.Id, task.StatusId })
            .ToDictionaryAsync(task => task.Id, task => task.StatusId, ct);

        foreach (var entry in changedTasks) {
            var task = entry.Entity;
            if (entry.State == EntityState.Deleted || !task.IsActive)
                activeTasks.Remove(task.Id);
            else
                activeTasks[task.Id] = task.StatusId;
        }

        boardEntry.Entity.ReevaluateCompletion(activeTasks.Values.Select(statusId => statuses[statusId]).ToArray());
    }
}
