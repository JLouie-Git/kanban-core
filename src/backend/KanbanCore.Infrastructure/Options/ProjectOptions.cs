using KanbanCore.Application.Common.Constants;

namespace KanbanCore.Infrastructure.Options;

public sealed class ProjectOptions
{
    public const string SectionName = "Projects";
    public int MaxMembershipsPerUser { get; set; } = Constants.MaxProjects;
}
