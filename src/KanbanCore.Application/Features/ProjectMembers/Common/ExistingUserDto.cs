namespace KanbanCore.Application.Features.ProjectMembers.Common
{
    public sealed record ExistingUserDto(string UserId, bool IsActive, bool IsAdmin);
}
