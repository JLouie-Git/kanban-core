namespace KanbanCore.Application.Features.Boards.Create
{
    public sealed record CreateBoardResponse(
        Guid Id,
        Guid ProjectId,
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate
    );
}
