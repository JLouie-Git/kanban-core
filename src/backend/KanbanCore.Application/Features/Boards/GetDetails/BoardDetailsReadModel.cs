namespace KanbanCore.Application.Features.Boards.GetDetails
{
    public sealed record BoardDetailsReadModel(
        Guid Id,
        Guid ProjectId,
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        uint Version,
        bool IsCompleted = false,
        DateTime? CompletedAt = null
    );
}
