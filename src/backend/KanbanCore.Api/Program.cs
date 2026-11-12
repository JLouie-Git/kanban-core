using KanbanCore.Api.Seeding;
using KanbanCore.Api.Startup;
using KanbanCore.Application;
using KanbanCore.Infrastructure;
using KanbanCore.Api.Realtime;

public partial class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        if (builder.Environment.IsProduction())
            builder.Services.AddProductionTransport(builder.Configuration);

        builder.Services.AddApiAuthentication(builder.Configuration);
        builder.Services.AddKanbanRealtime();
        builder.Services.AddAuthenticationEmail(builder.Configuration, builder.Environment.IsDevelopment());
        builder.Services.AddAuthRateLimiting(builder.Configuration);
        builder.Services.AddApiForwardedHeaders(builder.Configuration);
        builder.Services.AddApiCors(builder.Configuration);
        builder.Services.AddApiControllers();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddApiOpenApi();
        builder.Services.AddApiAuthenticationServices();

        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddMemoryCache();
        builder.Services.AddApplication();

        var app = builder.Build();
        await app.SeedTestUsersAsync();

        if (app.Environment.IsDevelopment()) {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseApiExceptionHandling();
        app.UseForwardedHeaders();
        if (app.Environment.IsProduction())
            app.UseProductionTransport(app.Configuration);
        app.UseCors(CorsExtensions.PolicyName);
        if (!app.Environment.IsProduction())
            app.UseHttpsRedirection();
        app.UseWebSockets();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        app.MapControllers();
        app.MapHub<KanbanHub>(KanbanHub.Endpoint, options => options.CloseOnAuthenticationExpiration = true);
        await app.SeedIdentityAsync();
        app.Run();
    }
}
