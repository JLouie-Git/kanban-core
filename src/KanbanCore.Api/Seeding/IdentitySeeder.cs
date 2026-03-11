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
            var adminByEmail = await userManager.FindByEmailAsync(adminEmail);

            if (adminByEmail is not null)
            {
                if (!await userManager.IsInRoleAsync(adminByEmail, "Admin"))
                {
                    var addToRole = await userManager.AddToRoleAsync(adminByEmail, "Admin");
                    if (!addToRole.Succeeded)
                    {
                        var msg = string.Join("; ", addToRole.Errors.Select(e => $"{e.Code}:{e.Description}"));
                        throw new InvalidOperationException($"Admin role seed failed: {msg}");
                    }
                }

                return;
            }

            var existingByUsername = await userManager.FindByNameAsync(adminUsername);
            if (existingByUsername is not null)
            {
                throw new InvalidOperationException($"Cannot seed default admin. Username '{adminUsername}' is already in use by a non-canonical account.");
            }

            var admin = new ApplicationUser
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

            var addRole = await userManager.AddToRoleAsync(admin, "Admin");
            if (!addRole.Succeeded)
            {
                var msg = string.Join("; ", addRole.Errors.Select(e => $"{e.Code}:{e.Description}"));
                throw new InvalidOperationException($"Admin role seed failed: {msg}");
            }
        }
    }
}
