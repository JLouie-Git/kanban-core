namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed record ProjectMemberReadModel(
        string UserId,
        string? DisplayName,
        string UserName,
        string Email,
        string ProjectRole,
        DateTime JoinedAt,
        DateTime? LeftAt,
        bool IsActive
    );
}
