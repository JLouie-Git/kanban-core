using KanbanCore.Application.Features.Boards;

namespace KanbanCore.Application.Common.Abstractions;

public interface IBoardChangeNotifier
{
    Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default);
}
