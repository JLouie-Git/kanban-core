namespace KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers
{
    public sealed record AvailableUserDto(
        string UserId,
        string? DisplayName,
        string UserName,
        string Email
    );
}
