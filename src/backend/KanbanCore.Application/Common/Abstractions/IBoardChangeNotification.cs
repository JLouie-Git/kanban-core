namespace KanbanCore.Application.Common.Abstractions;

public interface IBoardChangeNotification
{
    Guid BoardId { get; }
}
