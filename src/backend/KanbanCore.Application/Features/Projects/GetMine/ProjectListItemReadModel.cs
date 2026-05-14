namespace KanbanCore.Application.Features.Projects.GetMine
{
    public sealed record ProjectListItemReadModel(
        Guid Id,
        string Name,
        string Description,
        bool IsActive
    );
}
