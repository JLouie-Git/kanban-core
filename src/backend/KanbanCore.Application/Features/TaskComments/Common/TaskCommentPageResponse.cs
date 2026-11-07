namespace KanbanCore.Application.Features.TaskComments.Common;

public sealed record TaskCommentPageResponse(IReadOnlyList<TaskCommentResponse> Items, string? NextCursor);
