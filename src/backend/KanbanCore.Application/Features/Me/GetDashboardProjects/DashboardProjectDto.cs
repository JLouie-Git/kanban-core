using System.Text.Json.Serialization;
using KanbanCore.Application.Features.Projects.GetDetails;

namespace KanbanCore.Application.Features.Me.GetDashboardProjects
{
    public sealed record DashboardProjectDto(
        Guid ProjectId,
        string Name,
        bool IsActive,
        ProjectOwnerResponse Owner,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActiveBoardCount,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActiveMemberCount);
}
