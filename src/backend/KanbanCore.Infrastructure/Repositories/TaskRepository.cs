using KanbanCore.Domain.Enums;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using System.Data;
using KanbanCore.Application.Features.Tasks.Common;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.ActiveState;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class TaskRepository : ITaskRepository
    {
        private static readonly ActivityEventType[] RoutineTaskEventTypes = ActivityEventRules.RoutineTaskEventTypes.ToArray();
        private readonly KanbanDbContext _kanbanDbContext;
        private readonly AppDbContext _appDbContext;

        public TaskRepository(KanbanDbContext kanbanDbContext, AppDbContext appDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
            _appDbContext = appDbContext;
        }

        public async Task<IReadOnlyList<DashboardTaskDto>> GetAssignedTaskPreviewAsync(
            string userId,
            StatusOutcome? outcome,
            int limit,
            CancellationToken ct)
        {
            var tasks = GetActiveAssignedTasksForMember(userId);

            if (outcome.HasValue)
                tasks = tasks.Where(task => task.Status.Outcome == outcome.Value);

            return await tasks
                .OrderBy(task => task.DueDate)
                .ThenByDescending(task => task.UpdatedAt)
                .ThenBy(task => task.Id)
                .Take(limit)
                .Select(task => new DashboardTaskDto(
                    task.Id,
                    task.Board.ProjectId,
                    task.BoardId,
                    task.StatusId,
                    task.Title,
                    task.Board.Project.Name,
                    task.Board.Name,
                    task.Status.Name,
                    task.Status.Outcome,
                    task.DueDate,
                    task.UpdatedAt))
                .ToListAsync(ct);
        }

        public Task<Dictionary<DateOnly, long>> CountAssignedTaskCompletionsByPeriodAsync(
            string userId, DateTime startUtc, DateTime endUtc, HistoryDateRange range, CancellationToken ct)
        {
            var groupByMonth = range != HistoryDateRange.Past5Years;
            var groupByDay = range == HistoryDateRange.Last30Days;

            var completionDates = GetActiveAssignedTasksForMember(userId)
                .Where(task => task.Status.Outcome == StatusOutcome.Completed &&
                    task.FinishedAt >= startUtc && task.FinishedAt < endUtc)
                .Select(task => task.FinishedAt!.Value);

            // Npgsql extracts date parts from timestamptz in UTC, independent of the session time zone.
            var periodCounts = completionDates
                .GroupBy(finishedAt => new
                {
                    finishedAt.Year,
                    Month = groupByMonth ? finishedAt.Month : 1,
                    Day = groupByDay ? finishedAt.Day : 1
                })
                .Select(group => new { group.Key.Year, group.Key.Month, group.Key.Day, Count = group.LongCount() });

            return periodCounts.ToDictionaryAsync(
                period => new DateOnly(period.Year, period.Month, period.Day),
                period => period.Count,
                ct);
        }

        public Task<Board?> GetBoardForTaskCreateAsync(
            Guid boardId,
            Guid columnId,
            string userId,
            CancellationToken ct)
        {
            return _kanbanDbContext.Boards
                .AsNoTracking()
                .Include(b => b.Project)
                    .ThenInclude(p => p.Members)
                .Include(b => b.Columns)
                .Include(b => b.Statuses)
                .Include(b => b.TaskItems)
                .Where(b =>
                    b.Id == boardId &&
                    b.Columns.Any(c => c.Id == columnId) &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<TaskDetailsReadModel?> GetDetailsForUserAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct)
        {
            var task = await _kanbanDbContext.TaskItems
                .AsNoTracking()
                .Where(t =>
                    t.Id == taskId &&
                    t.BoardId == boardId &&
                    (t.Board.Project.OwnerUserId == userId ||
                        t.Board.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(t => new TaskDetailsReadModel(
                    t.Id,
                    t.BoardId,
                    t.ColumnId,
                    t.StatusId,
                    t.Title,
                    t.Description,
                    t.AssigneeUserId,
                    null,
                    null,
                    t.Order,
                    t.DueDate,
                    t.CreatedAt,
                    t.UpdatedAt,
                    t.Version,
                    t.IsActive,
                    t.Status.Outcome,
                    t.FinishedAt))
                .FirstOrDefaultAsync(ct);

            if (task?.AssigneeUserId is null)
                return task;

            var assignee = await GetTaskAssigneesByIdAsync(new[] { task.AssigneeUserId }, ct);
            if (!assignee.TryGetValue(task.AssigneeUserId, out var taskAssignee))
                return task;

            return task with
            {
                AssigneeDisplayName = taskAssignee.DisplayName,
                AssigneeUserName = taskAssignee.UserName
            };
        }

        public async Task<IReadOnlyList<TaskListItemReadModel>?> GetTasksForColumnForUserAsync(
            Guid boardId,
            Guid columnId,
            string userId,
            CancellationToken ct)
        {
            var tasks = await _kanbanDbContext.Columns
                .AsNoTracking()
                .Where(c =>
                    c.Id == columnId &&
                    c.BoardId == boardId &&
                    (c.Board.Project.OwnerUserId == userId ||
                        c.Board.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(c => c.TaskItems
                    .OrderBy(t => t.Order)
                    .ThenBy(t => t.Id)
                    .Select(t => new TaskListItemReadModel(
                        t.Id,
                        t.BoardId,
                        t.ColumnId,
                        t.StatusId,
                        t.Title,
                        t.AssigneeUserId,
                        null,
                        null,
                        t.Order,
                        t.DueDate,
                        t.Version,
                        t.IsActive,
                        t.Status.Outcome,
                        t.FinishedAt))
                    .ToList())
                .FirstOrDefaultAsync(ct);

            if (tasks is null)
                return null;

            var assigneeIds = tasks
                .Select(task => task.AssigneeUserId)
                .OfType<string>()
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();

            if (assigneeIds.Count == 0)
                return tasks;

            var assignees = await GetTaskAssigneesByIdAsync(assigneeIds, ct);
            return tasks
                .Select(task =>
                {
                    if (task.AssigneeUserId is null || !assignees.TryGetValue(task.AssigneeUserId, out var assignee))
                        return task;

                    return task with
                    {
                        AssigneeDisplayName = assignee.DisplayName,
                        AssigneeUserName = assignee.UserName
                    };
                })
                .ToList();
        }

        public Task<TaskItem?> GetTaskForUpdateAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct)
        {
            return _kanbanDbContext.TaskItems
                .Include(t => t.Board)
                    .ThenInclude(b => b.Project)
                .Where(t =>
                    t.Id == taskId &&
                    t.BoardId == boardId &&
                    (t.Board.Project.OwnerUserId == userId ||
                        t.Board.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .FirstOrDefaultAsync(ct);
        }

        public Task<TaskUpdateContext?> GetTaskUpdateContextAsync(
            Guid boardId, Guid taskId, string userId, Guid statusId, string title, string? assigneeUserId, CancellationToken ct)
        {
            var normalizedTitle = NameNormalizer.Normalize(title);
            return _kanbanDbContext.TaskItems
                .Include(task => task.Board).ThenInclude(board => board.Project)
                .Where(task => task.Id == taskId && task.BoardId == boardId &&
                    (task.Board.Project.OwnerUserId == userId ||
                        task.Board.Project.Members.Any(member => member.UserId == userId && member.IsActive)))
                .Select(task => new TaskUpdateContext(
                    task,
                    _kanbanDbContext.Columns.Any(column => column.BoardId == boardId && column.Id == task.ColumnId && !column.IsActive),
                    _kanbanDbContext.Statuses.Where(status => status.BoardId == boardId && status.Id == statusId)
                        .Select(status => (bool?)status.IsActive).FirstOrDefault(),
                    _kanbanDbContext.TaskItems.Any(other => other.BoardId == boardId && other.Id != task.Id &&
                        other.NormalizedTitle == normalizedTitle),
                    assigneeUserId == null || assigneeUserId == task.AssigneeUserId ||
                        task.Board.Project.Members.Any(member => member.UserId == assigneeUserId && member.IsActive)))
                .SingleOrDefaultAsync(ct);
        }

        public Task<TaskPositionContext?> GetTaskPositionContextAsync(
            Guid boardId, Guid taskId, string userId, Guid targetColumnId, CancellationToken ct)
            => _kanbanDbContext.TaskItems.Include(task => task.Board).ThenInclude(board => board.Project)
                .Where(task => task.Id == taskId && task.BoardId == boardId &&
                    (task.Board.Project.OwnerUserId == userId ||
                        task.Board.Project.Members.Any(member => member.UserId == userId && member.IsActive)))
                .Select(task => new TaskPositionContext(task,
                    _kanbanDbContext.Columns.Where(column => column.BoardId == boardId && column.Id == targetColumnId)
                        .Select(column => (bool?)column.IsActive).FirstOrDefault()))
                .SingleOrDefaultAsync(ct);

        public Task<TaskActiveStateContext?> GetTaskActiveStateContextAsync(
            Guid boardId, Guid taskId, string userId, CancellationToken ct)
            => _kanbanDbContext.TaskItems.Include(task => task.Board).ThenInclude(board => board.Project)
                .Where(task => task.Id == taskId && task.BoardId == boardId &&
                    (task.Board.Project.OwnerUserId == userId ||
                        task.Board.Project.Members.Any(member => member.UserId == userId && member.IsActive)))
                .Select(task => new TaskActiveStateContext(task,
                    _kanbanDbContext.Columns.Any(column => column.BoardId == boardId && column.Id == task.ColumnId && !column.IsActive),
                    _kanbanDbContext.Statuses.Any(status => status.BoardId == boardId && status.Id == task.StatusId && !status.IsActive)))
                .SingleOrDefaultAsync(ct);

        public Task<bool> TaskVersionMatchesAsync(Guid taskId, uint version, CancellationToken ct)
            => _kanbanDbContext.TaskItems
                .AsNoTracking()
                .AnyAsync(task => task.Id == taskId && task.Version == version, ct);

        public Task<bool> TaskExistsAsync(Guid taskId, CancellationToken ct)
            => _kanbanDbContext.TaskItems.AsNoTracking().AnyAsync(task => task.Id == taskId, ct);

        public Task<TaskWorkflowState> GetWorkflowStateAsync(Guid taskId, CancellationToken ct)
            => WorkflowStates(_kanbanDbContext.TaskItems.Where(task => task.Id == taskId)).SingleAsync(ct);

        public async Task<IReadOnlyList<TaskWorkflowState>> GetWorkflowStatesForStatusAsync(Guid statusId, CancellationToken ct)
            => await WorkflowStates(_kanbanDbContext.TaskItems.Where(task => task.StatusId == statusId)).ToListAsync(ct);

        public Task<bool> StatusExistsForBoardAsync(
            Guid boardId,
            Guid statusId,
            CancellationToken ct)
            => _kanbanDbContext.Statuses
                .AsNoTracking()
                .AnyAsync(status => status.BoardId == boardId && status.Id == statusId, ct);

        public Task<bool> TaskTitleExistsAsync(
            Guid boardId,
            string title,
            Guid excludedTaskId,
            CancellationToken ct)
        {
            var normalizedTitle = NameNormalizer.Normalize(title);

            return _kanbanDbContext.TaskItems
                .AsNoTracking()
                .AnyAsync(
                    task => task.BoardId == boardId &&
                        task.Id != excludedTaskId &&
                        task.NormalizedTitle == normalizedTitle,
                    ct);
        }

        public Task<bool> ActiveProjectMemberExistsAsync(
            Guid projectId,
            string userId,
            CancellationToken ct)
            => _kanbanDbContext.ProjectMembers
                .AsNoTracking()
                .AnyAsync(member =>
                    member.ProjectId == projectId &&
                    member.UserId == userId &&
                    member.IsActive,
                    ct);

        public Task<TaskDeletionContext?> GetTaskForDeletionAsync(
            Guid boardId,
            Guid taskId,
            string userId,
            CancellationToken ct)
        {
            return _kanbanDbContext.TaskItems
                .Include(task => task.Board)
                    .ThenInclude(board => board.Project)
                .Where(task =>
                    task.Id == taskId &&
                    task.BoardId == boardId &&
                    (task.Board.Project.OwnerUserId == userId ||
                        task.Board.Project.Members.Any(member => member.UserId == userId && member.IsActive)))
                .Select(task => new TaskDeletionContext(
                    task,
                    _kanbanDbContext.TaskComments.Any(comment => comment.TaskId == task.Id),
                    // Unknown events also match because only explicit routine types are excluded.
                    _kanbanDbContext.Activities.Any(activity =>
                        activity.TaskId == task.Id && !RoutineTaskEventTypes.Contains(activity.EventType))))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Status> AddAtOrderAsync(TaskItem task, CancellationToken ct)
        {
            var currentTransaction = _kanbanDbContext.Database.CurrentTransaction;
            if (currentTransaction is not null) {
                if (!ReferenceEquals(currentTransaction, _kanbanDbContext.UnitOfWorkTransaction))
                    throw new InvalidOperationException("Task creation can only join a transaction owned by the Kanban unit of work.");

                if (currentTransaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
                    throw new InvalidOperationException("Task creation requires a serializable transaction.");
            }

            var requestedOrder = task.Order;
            Status? assignedStatus = null;

            try {
                // Insert the task and shift following tasks within each transaction attempt.
                async Task AddTaskAtRequestedOrderAsync(bool isRetry)
                {
                    if (isRetry)
                        task.SetOrder(requestedOrder);

                    var columnTasks = await _kanbanDbContext.TaskItems
                        .Where(existingTask =>
                            existingTask.BoardId == task.BoardId &&
                            existingTask.ColumnId == task.ColumnId)
                        .OrderBy(task => task.Order)
                        .ThenBy(task => task.Id)
                        .ToListAsync(ct);

                    var targetOrder = Math.Min(task.Order, columnTasks.Count + 1);

                    foreach (var existingTask in columnTasks
                        .Where(existingTask => existingTask.Order >= targetOrder)
                        .OrderByDescending(existingTask => existingTask.Order))
                    {
                        existingTask.SetOrder(existingTask.Order + 1);
                        await SaveChangesAsync(ct);
                    }

                    task.SetOrder(targetOrder);

                    // Track only this task: retries can retain navigation objects from a rolled-back attempt.
                    _kanbanDbContext.Entry(task).State = EntityState.Added;
                    assignedStatus = await SaveChangesWithOutcomeAsync(task.StatusId, ct);
                }

                if (currentTransaction is not null) {
                    // The application unit of work owns the transaction, retries, and final commit.
                    await AddTaskAtRequestedOrderAsync(false);
                } else {
                    await ExecuteSerializableTransactionAsync(
                        operation: AddTaskAtRequestedOrderAsync,
                        // Confirm task creation after an uncertain commit.
                        verifySucceeded: verificationCt => TaskPersistenceMatchesAsync(
                            task.Id,
                            shouldExist: true,
                            verificationCt),
                        ct);
                }

                return assignedStatus ?? throw new InvalidOperationException("The assigned status was not resolved during task creation.");
            } catch (PostgresException ex) when (IsSerializationFailure(ex)) {
                DetachChangedTasks();
                throw new ConcurrencyException("Task order was modified by another user.");
            }
        }

        public async Task MoveToPositionAsync(
            TaskItem task,
            Guid targetColumnId,
            int order,
            uint version,
            CancellationToken ct)
        {
            var currentTransaction = _kanbanDbContext.Database.CurrentTransaction;
            if (currentTransaction is not null) {
                if (!ReferenceEquals(currentTransaction, _kanbanDbContext.UnitOfWorkTransaction) ||
                    currentTransaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
                    throw new InvalidOperationException("Task movement requires the serializable Kanban unit-of-work transaction.");

                SetOriginalXmin(task, version);
                if (task.ColumnId == targetColumnId)
                    await ReorderWithinColumnAsync(task, order, ct);
                else
                    await MoveAcrossColumnsAsync(task, targetColumnId, order, ct);
                await SaveChangesAsync(ct);
                return;
            }

            try
            {
                // Reload on retries and apply the requested task position atomically.
                await ExecuteSerializableTransactionAsync(operation: async isRetry =>
                {
                    var taskForAttempt = isRetry
                        ? await LoadTaskForRetryAsync(task.Id, ct)
                        : task;

                    SetOriginalXmin(taskForAttempt, version);

                    if (taskForAttempt.ColumnId == targetColumnId)
                        await ReorderWithinColumnAsync(taskForAttempt, order, ct);
                    else
                        await MoveAcrossColumnsAsync(taskForAttempt, targetColumnId, order, ct);

                    await SaveChangesAsync(ct);

                }, verifySucceeded: null, ct);
            }
            catch (PostgresException ex) when (IsSerializationFailure(ex))
            {
                DetachChangedTasks();
                throw new ConcurrencyException("Task order was modified by another user.");
            }
        }

        public async Task DeleteAndCompactAsync(
            TaskItem task,
            uint version,
            CancellationToken ct)
        {
            var currentTransaction = _kanbanDbContext.Database.CurrentTransaction;
            if (currentTransaction is not null) {
                if (!ReferenceEquals(currentTransaction, _kanbanDbContext.UnitOfWorkTransaction) ||
                    currentTransaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
                    throw new InvalidOperationException("Task deletion requires the serializable Kanban unit-of-work transaction.");
            }

            try
            {
                // Delete the task and compact its column within each transaction attempt.
                async Task DeleteTaskAndCompactAsync(bool isRetry)
                {
                    var taskForAttempt = isRetry
                        ? await LoadTaskForRetryAsync(task.Id, ct)
                        : task;

                    SetOriginalXmin(taskForAttempt, version);

                    var boardId = taskForAttempt.BoardId;
                    var columnId = taskForAttempt.ColumnId;
                    var deletedOrder = taskForAttempt.Order;

                    _kanbanDbContext.TaskItems.Remove(taskForAttempt);
                    await SaveChangesAsync(ct);

                    var remainingTasks = await _kanbanDbContext.TaskItems
                        .Where(existingTask =>
                            existingTask.BoardId == boardId &&
                            existingTask.ColumnId == columnId &&
                            existingTask.Order > deletedOrder)
                        .OrderBy(existingTask => existingTask.Order)
                        .ThenBy(existingTask => existingTask.Id)
                        .ToListAsync(ct);

                    foreach (var remainingTask in remainingTasks)
                    {
                        remainingTask.SetOrder(remainingTask.Order - 1);
                        await SaveChangesAsync(ct);
                    }
                }

                if (currentTransaction is not null) {
                    // The application unit of work owns validation, retries, and the final commit.
                    await DeleteTaskAndCompactAsync(false);
                } else {
                    await ExecuteSerializableTransactionAsync(
                        operation: DeleteTaskAndCompactAsync,
                        // Confirm task deletion after an uncertain commit.
                        verifySucceeded: verificationCt => TaskPersistenceMatchesAsync(
                            task.Id,
                            shouldExist: false,
                            verificationCt),
                        ct);
                }
            } catch (PostgresException ex) when (IsSerializationFailure(ex)) {
                DetachChangedTasks();
                throw new ConcurrencyException("Task order was modified by another user.");
            }
        }

        public void SetOriginalXmin(TaskItem task, uint version)
        {
            _kanbanDbContext.Entry(task)
                .Property(t => t.Version)
                .OriginalValue = version;
        }

        public Task SaveChangesAsync(CancellationToken ct)
        {
            return SaveChangesWithOutcomeAsync(assignedStatusId: null, ct);
        }

        private IQueryable<TaskItem> GetActiveAssignedTasksForMember(string userId)
        {
            return _kanbanDbContext.TaskItems
                .AsNoTracking()
                .Where(task =>
                    task.AssigneeUserId == userId &&
                    task.IsActive &&
                    task.Board.IsActive &&
                    task.Board.Project.IsActive &&
                    task.Board.Project.Members.Any(member => member.UserId == userId && member.IsActive));
        }

        private static IQueryable<TaskWorkflowState> WorkflowStates(IQueryable<TaskItem> tasks)
            => tasks.AsNoTracking().Select(task => new TaskWorkflowState(
                task.Id, task.Title, task.Board.ProjectId, task.Board.Project.Name, task.BoardId, task.Board.Name,
                task.ColumnId, task.Column.Name, task.StatusId, task.Status.Name, task.Status.Outcome,
                task.FinishedAt, task.Board.FinishedAt));

        private async Task ExecuteSerializableTransactionAsync(
            Func<bool, Task> operation,
            Func<CancellationToken, Task<bool>>? verifySucceeded,
            CancellationToken ct)
        {
            if (!_kanbanDbContext.Database.IsRelational())
            {
                await operation(false);
                return;
            }

            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            var attempt = 0;

            if (verifySucceeded is null)
            {
                // Retry the operation in a serializable transaction without commit verification.
                await strategy.ExecuteAsync(async () =>
                {
                    var isRetry = attempt++ > 0;
                    if (isRetry)
                        _kanbanDbContext.ChangeTracker.Clear();

                    await using var transaction = await _kanbanDbContext.Database
                        .BeginTransactionAsync(IsolationLevel.Serializable, ct);
                    await operation(isRetry);
                    await transaction.CommitAsync(ct);
                });
                return;
            }

            // Execute the operation with retry-aware tracked state.
            async Task<bool> ExecuteOperationAsync(
                (Func<bool, Task> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
                CancellationToken transactionCt)
            {
                var isRetry = attempt++ > 0;
                if (isRetry)
                    _kanbanDbContext.ChangeTracker.Clear();

                await state.Operation(isRetry);
                return true;
            }

            // Verify commit success using fresh tracked state.
            Task<bool> VerifyOperationCommittedAsync(
                (Func<bool, Task> Operation, Func<CancellationToken, Task<bool>> VerifySucceeded) state,
                CancellationToken verificationCt)
            {
                _kanbanDbContext.ChangeTracker.Clear();
                return state.VerifySucceeded(verificationCt);
            }

            await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                strategy: strategy,
                state: (operation, verifySucceeded),
                operation: ExecuteOperationAsync,
                verifySucceeded: VerifyOperationCommittedAsync,
                // Use serializable isolation for both initial and retried task writes.
                beginTransaction: (context, transactionCt) =>
                    context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                cancellationToken: ct);
        }

        private async Task<bool> TaskPersistenceMatchesAsync(
            Guid taskId,
            bool shouldExist,
            CancellationToken ct)
        {
            var exists = await _kanbanDbContext.TaskItems
                .AsNoTracking()
                .AnyAsync(task => task.Id == taskId, ct);

            return exists == shouldExist;
        }

        private Task<TaskItem> LoadTaskForRetryAsync(Guid taskId, CancellationToken ct)
        {
            return _kanbanDbContext.TaskItems
                .SingleAsync(task => task.Id == taskId, ct);
        }

        private async Task<Status?> SaveChangesWithOutcomeAsync(Guid? assignedStatusId, CancellationToken ct)
        {
            try {
                if (!_kanbanDbContext.Database.IsRelational() || _kanbanDbContext.Database.CurrentTransaction is not null) {
                    var assignedStatus = await ApplyOutcomeAsync(assignedStatusId, ct);
                    await _kanbanDbContext.SaveChangesAsync(ct);
                    return assignedStatus;
                }

                return await SaveTaskChangesInTransactionAsync(assignedStatusId, ct);
            } catch (DbUpdateConcurrencyException) {
                DetachChangedTasks();
                throw new ConcurrencyException("Task was modified by another user.");
            } catch (PostgresException ex) when (IsSerializationFailure(ex)) {
                DetachChangedTasks();
                throw new ConcurrencyException("Task was modified by another user.");
            } catch (DbUpdateException ex) when (IsSerializationFailure(ex.InnerException)) {
                DetachChangedTasks();
                throw new ConcurrencyException("Task order was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation) {
                DetachChangedTasks();

                if (pgEx.ConstraintName == "FK_TaskComments_Tasks_TaskId")
                    throw new ConflictException("Tasks with comments or replies cannot be permanently deleted.");

                if (pgEx.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                    throw new ConflictException("Column or status does not belong to the board.");

                var message = pgEx.ConstraintName switch {
                    "IX_Tasks_BoardId_NormalizedTitle" => "Task title already exists.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }

        private async Task<Status?> SaveTaskChangesInTransactionAsync(Guid? assignedStatusId, CancellationToken ct)
        {
            var strategy = _kanbanDbContext.Database.CreateExecutionStrategy();
            Status? assignedStatus = null;
            (Guid Id, uint Version)? writtenTask = null;

            // Apply outcomes and retain the written task version for commit verification.
            async Task<int> SaveTaskChangesAsync(CancellationToken transactionCt)
            {
                writtenTask = null;
                assignedStatus = await ApplyOutcomeAsync(assignedStatusId, transactionCt);
                var changes = await _kanbanDbContext.SaveChangesAsync(acceptAllChangesOnSuccess: false, transactionCt);

                var changedTaskEntry = _kanbanDbContext.ChangeTracker.Entries<TaskItem>()
                    .FirstOrDefault(entry => entry.State is EntityState.Added or EntityState.Modified);
                if (changedTaskEntry is not null)
                    writtenTask = (changedTaskEntry.Entity.Id, changedTaskEntry.Property(task => task.Version).CurrentValue);

                return changes;
            }

            // Confirm this write's task version after an uncertain commit.
            Task<bool> VerifyTaskCommitAsync(CancellationToken verificationCt)
            {
                if (writtenTask is null)
                    return Task.FromResult(false);

                var savedTask = writtenTask.Value;
                return _kanbanDbContext.TaskItems
                    .AsNoTracking()
                    .AnyAsync(task => task.Id == savedTask.Id && task.Version == savedTask.Version, verificationCt);
            }

            await strategy.ExecuteInTransactionAsync(
                operation: SaveTaskChangesAsync,
                verifySucceeded: VerifyTaskCommitAsync,
                cancellationToken: ct);
            _kanbanDbContext.ChangeTracker.AcceptAllChanges();

            return assignedStatus;
        }

        private void DetachChangedTasks()
        {
            BoardFinishedStateUpdater.DetachChanges(_kanbanDbContext);
            var changedTaskEntries = _kanbanDbContext.ChangeTracker
                .Entries<TaskItem>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();

            foreach (var entry in changedTaskEntries)
                entry.State = EntityState.Detached;
        }

        private async Task<Status?> ApplyOutcomeAsync(Guid? assignedStatusId, CancellationToken ct)
        {
            Status? assignedStatus = null;
            var tasks = _kanbanDbContext.ChangeTracker.Entries<TaskItem>()
                .Where(entry => entry.State == EntityState.Added ||
                    (entry.State == EntityState.Modified &&
                        entry.Properties.Any(property => property.IsModified &&
                            property.Metadata.Name is not nameof(TaskItem.Order) and not nameof(TaskItem.UpdatedAt))))
                .Select(entry => entry.Entity)
                .ToList();

            var originalStatusIds = tasks.Where(task => _kanbanDbContext.Entry(task).State != EntityState.Added)
                .Select(task => _kanbanDbContext.Entry(task).Property(task => task.StatusId).OriginalValue);
            var statuses = new Dictionary<Guid, Status>();

            foreach (var statusId in tasks.Select(task => task.StatusId).Concat(originalStatusIds).Distinct().Order())
            {
                // Hold the status stable until task writes commit. Status configuration writes
                // take the exclusive counterpart before reevaluating the assigned tasks.
                var query = _kanbanDbContext.Database.IsRelational()
                    ? _kanbanDbContext.Statuses.FromSqlInterpolated($"SELECT *, xmin FROM \"Statuses\" WHERE \"Id\" = {statusId} FOR SHARE")
                    : _kanbanDbContext.Statuses.Where(status => status.Id == statusId);
                var status = await query.AsNoTracking().SingleOrDefaultAsync(ct);
                if (status is null)
                    throw new ConflictException("Status no longer exists.");

                if (status.Id == assignedStatusId)
                    assignedStatus = status;

                statuses[statusId] = status;
            }

            foreach (var task in tasks) {
                var entry = _kanbanDbContext.Entry(task);
                var previousOutcome = entry.State == EntityState.Added
                    ? StatusOutcome.None
                    : statuses[entry.Property(task => task.StatusId).OriginalValue].Outcome;
                task.ApplyStatusOutcome(statuses[task.StatusId], previousOutcome);
            }

            var boardId = tasks.FirstOrDefault()?.BoardId ?? _kanbanDbContext.ChangeTracker.Entries<TaskItem>()
                .FirstOrDefault(entry => entry.State == EntityState.Deleted)?.Entity.BoardId;
            if (boardId.HasValue)
                await BoardFinishedStateUpdater.ApplyAsync(_kanbanDbContext, boardId.Value, ct);

            return assignedStatus;
        }

        private Task<Dictionary<string, (string? DisplayName, string? UserName)>> GetTaskAssigneesByIdAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken ct)
        {
            if (userIds.Count == 0)
                return Task.FromResult(new Dictionary<string, (string? DisplayName, string? UserName)>());

            return _appDbContext.Users
                .AsNoTracking()
                .Where(user => userIds.Contains(user.Id))
                .Select(user => new
                {
                    user.Id,
                    user.DisplayName,
                    user.UserName
                })
                .ToDictionaryAsync(
                    user => user.Id,
                    user => (user.DisplayName, user.UserName),
                    ct);
        }

        private async Task ReorderWithinColumnAsync(TaskItem task, int order, CancellationToken ct)
        {
            var columnTasks = await _kanbanDbContext.TaskItems
                .Where(existingTask =>
                    existingTask.BoardId == task.BoardId &&
                    existingTask.ColumnId == task.ColumnId)
                .OrderBy(existingTask => existingTask.Order)
                .ThenBy(existingTask => existingTask.Id)
                .ToListAsync(ct);

            var originalOrder = task.Order;
            var targetOrder = Math.Min(order, columnTasks.Count);

            if (targetOrder == originalOrder)
                return;

            await TemporarilyClearTaskOrderAsync(task, ct);

            if (targetOrder < originalOrder)
            {
                foreach (var shiftedTask in columnTasks
                    .Where(existingTask =>
                        existingTask.Id != task.Id &&
                        existingTask.Order >= targetOrder &&
                        existingTask.Order < originalOrder)
                    .OrderByDescending(existingTask => existingTask.Order))
                {
                    shiftedTask.SetOrder(shiftedTask.Order + 1);
                    await SaveChangesAsync(ct);
                }
            }
            else
            {
                foreach (var shiftedTask in columnTasks
                    .Where(existingTask =>
                        existingTask.Id != task.Id &&
                        existingTask.Order > originalOrder &&
                        existingTask.Order <= targetOrder)
                    .OrderBy(existingTask => existingTask.Order))
                {
                    shiftedTask.SetOrder(shiftedTask.Order - 1);
                    await SaveChangesAsync(ct);
                }
            }

            task.SetOrder(targetOrder);
        }

        private async Task MoveAcrossColumnsAsync(
            TaskItem task,
            Guid targetColumnId,
            int order,
            CancellationToken ct)
        {
            await TemporarilyClearTaskOrderAsync(task, ct);

            var oldColumnTasks = await _kanbanDbContext.TaskItems
                .Where(existingTask =>
                    existingTask.BoardId == task.BoardId &&
                    existingTask.ColumnId == task.ColumnId &&
                    existingTask.Id != task.Id)
                .OrderBy(existingTask => existingTask.Order)
                .ThenBy(existingTask => existingTask.Id)
                .ToListAsync(ct);

            for (var index = 0; index < oldColumnTasks.Count; index++)
            {
                oldColumnTasks[index].SetOrder(index + 1);
                await SaveChangesAsync(ct);
            }

            var newColumnTasks = await _kanbanDbContext.TaskItems
                .Where(existingTask =>
                    existingTask.BoardId == task.BoardId &&
                    existingTask.ColumnId == targetColumnId)
                .OrderBy(existingTask => existingTask.Order)
                .ThenBy(existingTask => existingTask.Id)
                .ToListAsync(ct);

            var targetOrder = Math.Min(order, newColumnTasks.Count + 1);
            var insertionIndex = targetOrder - 1;

            for (var index = newColumnTasks.Count - 1; index >= insertionIndex; index--)
            {
                newColumnTasks[index].SetOrder(index + 2);
                await SaveChangesAsync(ct);
            }

            task.Move(targetColumnId, task.StatusId, targetOrder);
        }

        private Task TemporarilyClearTaskOrderAsync(TaskItem task, CancellationToken ct)
        {
            _kanbanDbContext.Entry(task)
                .Property(t => t.Order)
                .CurrentValue = 0;

            return SaveChangesAsync(ct);
        }

        private static bool IsSerializationFailure(Exception? ex)
            => ex is PostgresException postgresException &&
                postgresException.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected;
    }
}
