using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Features.Projects.Update;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanCore.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {
            services.AddScoped<CreateProjectHandler>();
            services.AddScoped<GetMyProjectHandler>();
            services.AddScoped<GetProjectDetailsHandler>();
            services.AddScoped<UpdateProjectHandler>();
            services.AddScoped<DeactivateProjectHandler>();
            services.AddScoped<ReactivateProjectHandler>();

            services.AddScoped<GetMyProfileHandler>();
            services.AddScoped<UpdateMyProfileHandler>();
            services.AddScoped<ChangeMyPasswordHandler>();
            return services;
        }
    }
}
