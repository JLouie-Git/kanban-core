using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Tasks.Common;

public sealed record TaskWorkflowState(
    Guid TaskId,
    string Title,
    Guid ProjectId,
    string ProjectName,
    Guid BoardId,
    string BoardName,
    Guid ColumnId,
    string ColumnName,
    Guid StatusId,
    string StatusName,
    StatusOutcome Outcome,
    DateTime? FinishedAt,
    DateTime? BoardFinishedAt);
