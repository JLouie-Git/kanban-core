using KanbanCore.Application.Features.ProjectMembers.AddMembers;

namespace KanbanCore.Application.Features.ProjectMembers.AddMembersBulk
{
    public sealed record AddProjectMemberResult(string UserId, AddProjectMemberStatus Status);
}
