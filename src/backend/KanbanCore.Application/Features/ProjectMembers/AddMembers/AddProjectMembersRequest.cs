namespace KanbanCore.Application.Features.ProjectMembers.AddMembers
{
    public sealed record AddProjectMembersRequest(IReadOnlyCollection<string> UserIds);
}
