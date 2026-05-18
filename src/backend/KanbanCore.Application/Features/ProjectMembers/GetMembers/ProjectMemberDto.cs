namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed record ProjectMemberDto(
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
