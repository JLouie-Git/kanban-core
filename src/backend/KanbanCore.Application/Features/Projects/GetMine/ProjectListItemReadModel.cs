namespace KanbanCore.Application.Features.Projects.GetMine
{
    public sealed record ProjectListItemReadModel(
        Guid Id,
        string Name,
        string Description,
        bool IsActive,
        DateTime UpdatedAt,
        int BoardCount,
        int MemberCount
    );
}
