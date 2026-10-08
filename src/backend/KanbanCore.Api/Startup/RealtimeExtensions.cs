using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Startup;

public static class RealtimeExtensions
{
    public static IServiceCollection AddKanbanRealtime(this IServiceCollection services)
    {
        services.AddSignalR(options => options.AddFilter<KanbanHubFilter>());
        services.AddSingleton<BoardSubscriptions>();
        services.AddSingleton<BoardColumnNotificationQueue>();
        services.AddScoped<SignalRBoardChangeNotifier>();
        services.AddScoped<IBoardChangeNotifier, QueuedBoardChangeNotifier>();
        services.AddHostedService<BoardColumnNotificationHostedService>();
        return services;
    }
}
