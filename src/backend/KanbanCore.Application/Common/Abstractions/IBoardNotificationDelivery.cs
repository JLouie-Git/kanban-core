namespace KanbanCore.Application.Common.Abstractions;

public interface IBoardNotificationDelivery<in TNotification>
    where TNotification : class, IBoardChangeNotification
{
    Task NotifyAsync(TNotification notification, CancellationToken ct = default);
}
