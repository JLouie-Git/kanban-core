namespace KanbanCore.Application.Features.Boards.GetDrawerDetails
{
    public sealed record BoardDrawerDetailsReadModel(
        Guid Id,
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate,
        bool IsActive,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        uint Version,
        bool IsCompleted = false,
        DateTime? CompletedAt = null
    );
}
