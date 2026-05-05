namespace KanbanCore.Application.Features.Boards.Create
{
    public sealed record CreateBoardRequest(
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate
    );
}
