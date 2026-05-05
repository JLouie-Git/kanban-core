using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Persistence.Seeder
{
    public static class TestUserSeeder
    {
        public static async Task SeedAsync(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager)
        {
            const string roleName = "User";
            const string defaultPassword = "Test123!";

            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }

            for (int i = 1; i <= 200; i++)
            {
                var username = $"testuser{i}";
                var email = $"testuser{i}@test.com";

                var existingUser = await userManager.FindByNameAsync(username);
                if (existingUser != null)
                    continue;

                var user = new ApplicationUser
                {
                    UserName = username,
                    Email = email,
                    EmailConfirmed = true,
                };

                user.SetDisplayName($"Test User {i:D3}");

                var result = await userManager.CreateAsync(user, defaultPassword);
                if (!result.Succeeded)
                    throw new Exception(string.Join(", ", result.Errors.Select(e => e.Description)));

                await userManager.AddToRoleAsync(user, roleName);
            }
        }
    }
}
