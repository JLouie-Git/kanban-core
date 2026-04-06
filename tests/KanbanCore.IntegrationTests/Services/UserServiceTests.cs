using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Services
{
    public sealed class UserServiceTests : IntegrationTestBase
    {
        public UserServiceTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task GetExistingUsersStatusAsync_ShouldFlagInactiveAndAdminUsers()
        {
            await using (var db = CreateAppDbContext())
            {
                await SeedRoleAsync(db, ApplicationUserRoles.Admin, "role-admin");
                await SeedUserAsync(db, "active-user", true);
                await SeedUserAsync(db, "inactive-user", false);
                await SeedUserAsync(db, "admin-user", true);

                db.UserRoles.Add(new IdentityUserRole<string>
                {
                    UserId = "admin-user",
                    RoleId = "role-admin"
                });

                await db.SaveChangesAsync();
            }

            await using (var verifyKanbanDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var service = new UserService(verifyKanbanDb, verifyAppDb);

                var result = await service.GetExistingUsersStatusAsync(
                    new[] { "active-user", "inactive-user", "admin-user", "missing-user" },
                    CancellationToken.None);

                result.Should().BeEquivalentTo(new[]
                {
                    new { UserId = "active-user", IsActive = true, IsAdmin = false },
                    new { UserId = "inactive-user", IsActive = false, IsAdmin = false },
                    new { UserId = "admin-user", IsActive = true, IsAdmin = true }
                });
            }
        }

        [Fact]
        public async Task GetAvailableUsersForProjectAsync_ShouldExcludeActiveMembersAdminsAndUsersAtLimit_ButIncludeInactiveFormerMembers()
        {
            var targetProjectId = Guid.NewGuid();

            await using (var appDb = CreateAppDbContext())
            {
                await SeedRoleAsync(appDb, ApplicationUserRoles.Admin, "role-admin");
                await SeedUserAsync(appDb, "owner-user", true, "Owner User");
                await SeedUserAsync(appDb, "active-member", true, "Active Member");
                await SeedUserAsync(appDb, "former-member", true, "Former Member");
                await SeedUserAsync(appDb, "admin-user", true, "Admin User");
                await SeedUserAsync(appDb, "limit-user", true, "Limit User");
                await SeedUserAsync(appDb, "eligible-user", true, "Eligible User");

                appDb.UserRoles.Add(new IdentityUserRole<string>
                {
                    UserId = "admin-user",
                    RoleId = "role-admin"
                });

                await appDb.SaveChangesAsync();
            }

            await using (var kanbanDb = CreateKanbanDbContext())
            {
                var targetProject = new Project("Target Project", "Description", "owner-user");
                typeof(Project).GetProperty(nameof(Project.Id))!.SetValue(targetProject, targetProjectId);
                targetProject.AddMember("active-member");
                targetProject.AddMember("former-member");
                targetProject.RemoveMember("former-member");

                kanbanDb.Projects.Add(targetProject);

                for (var i = 0; i < 5; i++)
                {
                    var project = new Project($"Project {i}", "Description", $"owner-{i}");
                    project.AddMember("limit-user");
                    kanbanDb.Projects.Add(project);
                }

                await kanbanDb.SaveChangesAsync();
            }

            await using (var verifyKanbanDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var service = new UserService(verifyKanbanDb, verifyAppDb);

                var result = await service.GetAvailableUsersForProjectAsync(
                    targetProjectId,
                    null,
                    1,
                    10,
                    CancellationToken.None);

                result.Items.Select(x => x.UserId).Should().BeEquivalentTo(new[] { "eligible-user", "former-member" });
            }
        }

        private static async Task SeedRoleAsync(AppDbContext db, string roleName, string roleId)
        {
            db.Roles.Add(new IdentityRole
            {
                Id = roleId,
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant()
            });

            await db.SaveChangesAsync();
        }

        private static async Task SeedUserAsync(
            AppDbContext db,
            string userId,
            bool isActive,
            string? displayName = null)
        {
            var user = new ApplicationUser
            {
                Id = userId,
                UserName = userId,
                NormalizedUserName = userId.ToUpperInvariant(),
                Email = $"{userId}@test.com",
                NormalizedEmail = $"{userId}@test.com".ToUpperInvariant(),
                EmailConfirmed = true
            };

            user.SetDisplayName(displayName ?? userId);

            if (!isActive)
            {
                user.Deactivate();
            }

            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
    }
}
