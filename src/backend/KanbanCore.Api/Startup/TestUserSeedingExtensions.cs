using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence.Seeder;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Api.Startup;

public static class TestUserSeedingExtensions
{
    public static async Task SeedTestUsersAsync(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() &&
            app.Configuration.GetValue<bool>("Seeding:EnableTestUsers"))
        {
            using var scope = app.Services.CreateScope();

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

            await TestUserSeeder.SeedAsync(userManager, roleManager);
        }
    }
}
