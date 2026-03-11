using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Api.Seeding
{
    public static class IdentitySeeder
    {
        public static async Task SeedIdentityAsync(this WebApplication app)
        {
            using var scope = app.Services.CreateScope();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // Roles
            string[] roles = [
                ApplicationUserRoles.Admin, 
                ApplicationUserRoles.Manager, 
                ApplicationUserRoles.User
            ];

            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                    await roleManager.CreateAsync(new IdentityRole(role));
            }

            // Seeded admin (safe dev default) --- Optional
            // Subject to change (for later)
            var adminUsername = "Administrator";
            var adminEmail = "admin@local.test";
            var admin = await userManager.FindByEmailAsync(adminEmail) ?? await userManager.FindByNameAsync(adminUsername);

            if (admin is null)
            {
                admin = new ApplicationUser
                {
                    UserName = adminUsername,
                    Email = adminEmail,
                    EmailConfirmed = true
                };

                var create = await userManager.CreateAsync(admin, "Admin:12345!");
                if (!create.Succeeded)
                {
                    var msg = string.Join("; ", create.Errors.Select(e => $"{e.Code}:{e.Description}"));
                    throw new InvalidOperationException($"Admin seed failed: {msg}");
                }
            }

            if (!await userManager.IsInRoleAsync(admin, "Admin"))
                await userManager.AddToRoleAsync(admin, "Admin");
        }
    }
}
