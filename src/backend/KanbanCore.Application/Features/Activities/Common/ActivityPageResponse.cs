using KanbanCore.Application.Features.Activities.GetProjectList;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed record ActivityPageResponse(IReadOnlyList<ActivityResponse> Items, bool HasMore, string? NextCursor);
