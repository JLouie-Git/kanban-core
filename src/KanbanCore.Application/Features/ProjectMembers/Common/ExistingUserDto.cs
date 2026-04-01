namespace KanbanCore.Application.Features.ProjectMembers.Common
{
    public sealed record ExistingUserStatusDto(string UserId, bool IsActive, bool IsAdmin);
}
