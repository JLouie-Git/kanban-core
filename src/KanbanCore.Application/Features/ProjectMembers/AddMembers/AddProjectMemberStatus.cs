namespace KanbanCore.Application.Features.ProjectMembers.AddMembers
{
    public enum AddProjectMemberStatus
    {
        Added,
        AlreadyMember,
        NotFound,
        ProjectLimitReached,
        Invalid,
        Inactive,
        CannotAddOwner,
        AdminNotAllowed,
        Conflict
    }
}
