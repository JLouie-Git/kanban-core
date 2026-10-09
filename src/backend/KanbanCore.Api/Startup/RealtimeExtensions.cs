using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Startup;

public static class RealtimeExtensions
{
    public static IServiceCollection AddKanbanRealtime(this IServiceCollection services)
    {
        services.AddSignalR(options => options.AddFilter<KanbanHubFilter>());
        services.AddSingleton<BoardSubscriptions>();
        services.AddSingleton<BoardNotificationQueue<BoardColumnsChanged>>();
        services.AddSingleton<BoardNotificationQueue<BoardStatusesChanged>>();
        services.AddScoped<SignalRBoardChangeNotifier>();
        services.AddScoped<IBoardNotificationDelivery<BoardColumnsChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddScoped<IBoardNotificationDelivery<BoardStatusesChanged>>(
            provider => provider.GetRequiredService<SignalRBoardChangeNotifier>());
        services.AddScoped<IBoardChangeNotifier, QueuedBoardChangeNotifier>();
        services.AddHostedService<BoardNotificationHostedService<BoardColumnsChanged>>();
        services.AddHostedService<BoardNotificationHostedService<BoardStatusesChanged>>();
        return services;
    }
}
