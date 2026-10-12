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

            if (!await roleManager.RoleExistsAsync(roleName)) {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }

            for (int userNumber = 1; userNumber <= 200; userNumber++) {
                var username = $"testuser{userNumber}";
                var email = $"testuser{userNumber}@test.com";

                var existingUser = await userManager.FindByNameAsync(username);
                if (existingUser != null)
                    continue;

                var user = new ApplicationUser
                {
                    UserName = username,
                    Email = email,
                    EmailConfirmed = true,
                };

                user.SetDisplayName($"Test User {userNumber:D3}");

                var createUserResult = await userManager.CreateAsync(user, defaultPassword);
                if (!createUserResult.Succeeded)
                    throw new Exception(string.Join(", ", createUserResult.Errors.Select(e => e.Description)));

                await userManager.AddToRoleAsync(user, roleName);
            }
        }
    }
}
