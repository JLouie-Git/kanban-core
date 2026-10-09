using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;

namespace KanbanCore.Application.Common.Abstractions;

public interface IBoardChangeNotifier
{
    Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default);
    
    Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default);

    Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default);
}
