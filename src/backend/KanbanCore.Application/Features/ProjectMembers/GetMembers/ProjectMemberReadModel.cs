namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed record ProjectMemberReadModel(
        string UserId,
        string? DisplayName,
        string UserName,
        string Email,
        DateTime JoinedAt,
        bool IsActive
    );
}
