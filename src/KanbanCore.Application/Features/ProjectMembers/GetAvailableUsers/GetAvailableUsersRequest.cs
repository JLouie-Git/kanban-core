namespace KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers
{
    public sealed record GetAvailableUsersRequest(
        Guid ProjectId,
        string? Search,
        int Page,
        int PageSize
    );
}
