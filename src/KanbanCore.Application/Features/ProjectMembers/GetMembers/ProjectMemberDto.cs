namespace KanbanCore.Application.Features.ProjectMembers.GetMembers
{
    public sealed record ProjectMemberDto(
        string UserId,
        string? DisplayName,
        string UserName,
        string Email,
        DateTime JoinedAt,
        bool IsActive
    );
}
