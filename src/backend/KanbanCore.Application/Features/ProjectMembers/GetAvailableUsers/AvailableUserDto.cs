namespace KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers
{
    public sealed record AvailableUserDto(
        string Id,
        string? DisplayName,
        string Email,
        string? UserName = null
    );
}
