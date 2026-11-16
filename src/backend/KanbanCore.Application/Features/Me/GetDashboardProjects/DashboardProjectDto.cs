using System.Text.Json.Serialization;
using KanbanCore.Application.Features.Projects.GetDetails;

namespace KanbanCore.Application.Features.Me.GetDashboardProjects
{
    public sealed record DashboardProjectDto(
        Guid ProjectId,
        string Name,
        string Description,
        bool IsActive,
        ProjectOwnerResponse Owner,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActiveBoardCount,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActiveMemberCount);
}
