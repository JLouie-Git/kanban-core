namespace KanbanCore.Application.Features.Boards.Update
{
    public sealed record UpdateBoardRequest(
        string Name,
        string? Description,
        DateTime? StartDate,
        DateTime? EndDate,
        uint Version
    );
}
