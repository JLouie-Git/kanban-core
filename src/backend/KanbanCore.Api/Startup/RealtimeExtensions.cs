using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using KanbanCore.Api.HostedServices;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.TaskComments;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Startup;

public static class RealtimeExtensions
{
    public static IServiceCollection AddKanbanRealtime(this IServiceCollection services)
    {
        services.AddSignalR(options => options.AddFilter<KanbanHubFilter>());
        services.AddSingleton<BoardSubscriptions>();
        services.AddSingleton<BoardNotificationQueue<TaskCommentsChanged>>();
        services.AddScoped<IBoardNotificationDelivery<TaskCommentsChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddHostedService<BoardNotificationHostedService<TaskCommentsChanged>>();
        services.AddSingleton<BoardNotificationQueue<BoardTasksChanged>>();
        services.AddSingleton<BoardNotificationQueue<BoardColumnsChanged>>();
        services.AddSingleton<BoardNotificationQueue<BoardStatusesChanged>>();
        services.AddScoped<SignalRBoardChangeNotifier>();
        services.AddScoped<IBoardNotificationDelivery<BoardTasksChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddScoped<IBoardNotificationDelivery<BoardColumnsChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddScoped<IBoardNotificationDelivery<BoardStatusesChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddScoped<IBoardChangeNotifier, QueuedBoardChangeNotifier>();
        services.AddHostedService<BoardNotificationHostedService<BoardTasksChanged>>();
        services.AddHostedService<BoardNotificationHostedService<BoardColumnsChanged>>();
        services.AddHostedService<BoardNotificationHostedService<BoardStatusesChanged>>();
        return services;
    }
}
