using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.Tests.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace KanbanCore.Tests.Infrastructure
{
    public class UserServiceTests
    {
        private static DbContextOptions<AppDbContext> NewAppOptions()
        {
            return new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"app-user-service-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        private static DbContextOptions<KanbanDbContext> NewKanbanOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"kanban-user-service-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        // SQLite is required here so the test exercises the relational transaction path.
        private static DbContextOptions<AppDbContext> NewSqliteAppOptions(SqliteConnection connection)
        {
            return new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection)
                .EnableSensitiveDataLogging()
                .Options;
        }

        private static ApplicationUser CreateUser(
            string id,
            string email,
            string username,
            string displayName,
            bool isActive = true,
            DateTime? updatedAt = null)
        {
            var user = new ApplicationUser
            {
                Id = id,
                Email = email,
                UserName = username,
                NormalizedEmail = email.ToUpperInvariant(),
                NormalizedUserName = username.ToUpperInvariant()
            };

            user.SetDisplayName(displayName);

            if (!isActive)
            {
                user.Deactivate();
            }

            if (updatedAt.HasValue)
            {
                typeof(ApplicationUser)
                    .GetProperty(nameof(ApplicationUser.UpdatedAt))!
                    .SetValue(user, updatedAt.Value);
            }

            return user;
        }

        [Fact]
        public async Task GetAllUsersAsync_ShouldReturnPagedUsers()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);
            var now = DateTime.UtcNow;

            appDb.Users.AddRange(
                CreateUser("admin-user", "admin@test.com", "admin", "Admin User", updatedAt: now.AddMinutes(-10)),
                CreateUser("user-b", "bravo@test.com", "bravo", "Bravo User", updatedAt: now.AddMinutes(-5)),
                CreateUser("user-a", "alpha@test.com", "alpha", "Alpha User", isActive: false, updatedAt: now),
                CreateUser("user-c", "charlie@test.com", "charlie", "Charlie User", updatedAt: now.AddMinutes(-5)));
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.GetAllUsersAsync(null, null, 1, 2, CancellationToken.None);

            result.Page.Should().Be(1);
            result.PageSize.Should().Be(2);
            result.TotalCount.Should().Be(4);
            result.TotalPages.Should().Be(2);
            result.Items.Select(x => x.UserId).Should().Equal("user-b", "user-c");
            result.Items.Select(x => x.IsActive).Should().Equal(true, true);
        }

        [Fact]
        public async Task GetAllUsersAsync_ShouldSearchAndFilterByStatus()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Users.AddRange(
                CreateUser("admin-user", "admin@test.com", "admin", "Admin User"),
                CreateUser("user-b", "bravo@test.com", "bravo", "Bravo User"),
                CreateUser("user-a", "alpha@test.com", "alpha", "Alpha User", isActive: false),
                CreateUser("user-c", "charlie@test.com", "charlie", "Charlie User"));
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.GetAllUsersAsync("alpha", false, 1, 10, CancellationToken.None);

            result.TotalCount.Should().Be(1);
            result.Items.Single().UserId.Should().Be("user-a");
        }

        [Fact]
        public async Task GetAllUsersAsync_ShouldSearchDisplayNameWithUnicodeCasing()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Users.AddRange(
                CreateUser("elodie-user", "elodie@test.com", "elodie", "Élodie User"),
                CreateUser("other-user", "other@test.com", "other", "Other User"));
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.GetAllUsersAsync("élodie", null, 1, 10, CancellationToken.None);

            result.TotalCount.Should().Be(1);
            result.Items.Single().UserId.Should().Be("elodie-user");
        }

        [Fact]
        public async Task GetAllUsersAsync_ShouldIncludeProjectAndMembershipCounts()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Users.Add(CreateUser("target-user", "target@test.com", "target", "Target User"));
            await appDb.SaveChangesAsync();

            var activeOwnedProject = new Project("Active Owned", "Description", "target-user");
            var inactiveOwnedProject = new Project("Inactive Owned", "Description", "target-user");
            inactiveOwnedProject.Deactivate();

            var activeMembershipProject = new Project("Active Membership", "Description", "owner-1");
            activeMembershipProject.AddMember("target-user");

            var inactiveMembershipProject = new Project("Inactive Membership", "Description", "owner-2");
            inactiveMembershipProject.AddMember("target-user");
            inactiveMembershipProject.RemoveMember("target-user");

            var deactivatedMembershipProject = new Project("Deactivated Membership", "Description", "owner-3");
            deactivatedMembershipProject.AddMember("target-user");
            deactivatedMembershipProject.Deactivate();

            kanbanDb.Projects.AddRange(
                activeOwnedProject,
                inactiveOwnedProject,
                activeMembershipProject,
                inactiveMembershipProject,
                deactivatedMembershipProject);
            await kanbanDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.GetAllUsersAsync(null, null, 1, 10, CancellationToken.None);
            var user = result.Items.Single();

            user.OwnedProjectCount.Should().Be(2);
            user.ActiveOwnedProjectCount.Should().Be(1);
            user.InactiveOwnedProjectCount.Should().Be(1);
            user.ActiveMembershipCount.Should().Be(1);
            user.InactiveMembershipCount.Should().Be(2);
            user.DeactivatedProjectsCount.Should().Be(2);
        }

        [Fact]
        public async Task GetUserLookupAsync_ShouldReturnActiveUsersMatchingSearch()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Users.AddRange(
                CreateUser("active-target", "target@test.com", "target", "Target User"),
                CreateUser("inactive-target", "inactive-target@test.com", "inactive-target", "Inactive Target", isActive: false),
                CreateUser("other-user", "other@test.com", "other", "Other User"));
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.GetUserLookupAsync("target", 1, 10, CancellationToken.None);

            result.Items.Should().ContainSingle();
            result.Items.Single().Should().BeEquivalentTo(new
            {
                Id = "active-target",
                DisplayName = "Target User",
                Email = "target@test.com"
            });
            result.TotalCount.Should().Be(1);
        }

        [Fact]
        public async Task CountActiveAdminsAsync_ShouldCountOnlyActiveAdminUsers()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Roles.Add(new IdentityRole
            {
                Id = "role-admin",
                Name = ApplicationUserRoles.Admin,
                NormalizedName = ApplicationUserRoles.Admin.ToUpperInvariant()
            });

            appDb.Users.AddRange(
                CreateUser("active-admin", "active-admin@test.com", "active-admin", "Active Admin"),
                CreateUser("inactive-admin", "inactive-admin@test.com", "inactive-admin", "Inactive Admin", isActive: false),
                CreateUser("active-user", "active-user@test.com", "active-user", "Active User"));

            appDb.UserRoles.AddRange(
                new IdentityUserRole<string> { UserId = "active-admin", RoleId = "role-admin" },
                new IdentityUserRole<string> { UserId = "inactive-admin", RoleId = "role-admin" });

            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var result = await service.CountActiveAdminsAsync(CancellationToken.None);

            result.Should().Be(1);
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldThrow_WhenTargetIsLastActiveAdmin()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Roles.Add(new IdentityRole
            {
                Id = "role-admin",
                Name = ApplicationUserRoles.Admin,
                NormalizedName = ApplicationUserRoles.Admin.ToUpperInvariant()
            });

            appDb.Users.Add(CreateUser("active-admin", "active-admin@test.com", "active-admin", "Active Admin"));
            appDb.UserRoles.Add(new IdentityUserRole<string> { UserId = "active-admin", RoleId = "role-admin" });
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var act = () => service.DeactivateUserAsync("active-admin", CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Cannot deactivate the last active admin.");
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldSucceed_WhenUserIsAlreadyInactive()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new SaveCountingAppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("inactive-admin", "inactive-admin@test.com", "inactive-admin", "Inactive Admin", isActive: false);
            appDb.Roles.Add(new IdentityRole
            {
                Id = "role-admin",
                Name = ApplicationUserRoles.Admin,
                NormalizedName = ApplicationUserRoles.Admin.ToUpperInvariant()
            });

            appDb.Users.Add(user);
            appDb.UserRoles.Add(new IdentityUserRole<string> { UserId = "inactive-admin", RoleId = "role-admin" });
            await appDb.SaveChangesAsync();
            var updatedAt = user.UpdatedAt;

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.DeactivateUserAsync("inactive-admin", CancellationToken.None);

            user.IsActive.Should().BeFalse();
            user.UpdatedAt.Should().Be(updatedAt);
            appDb.SaveChangesAsyncCallCount.Should().Be(1);
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldMarkUserInactive()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("target-user", "target@test.com", "target", "Target User");
            appDb.Users.Add(user);
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.DeactivateUserAsync("target-user", CancellationToken.None);

            user.IsActive.Should().BeFalse();
            user.DeactivatedAt.Should().NotBeNull();
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldRevokeActiveRefreshTokens()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var now = DateTime.UtcNow;
            var user = CreateUser("target-user", "target@test.com", "target", "Target User");
            appDb.Users.AddRange(
                user,
                CreateUser("other-user", "other@test.com", "other", "Other User"));
            appDb.RefreshTokens.AddRange(
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "target-user",
                    TokenHash = "active-token",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1)
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "target-user",
                    TokenHash = "expired-token",
                    CreatedAt = now.AddDays(-16),
                    ExpiresAt = now.AddDays(-1)
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "target-user",
                    TokenHash = "already-revoked-token",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1),
                    RevokedAt = now.AddHours(-1)
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "other-user",
                    TokenHash = "other-active-token",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1)
                });
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.DeactivateUserAsync("target-user", CancellationToken.None);

            var tokens = await appDb.RefreshTokens
                .AsNoTracking()
                .ToDictionaryAsync(token => token.TokenHash);

            tokens["active-token"].RevokedAt.Should().NotBeNull();
            tokens["expired-token"].RevokedAt.Should().BeNull();
            tokens["already-revoked-token"].RevokedAt.Should().Be(now.AddHours(-1));
            tokens["other-active-token"].RevokedAt.Should().BeNull();
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldRevokeActiveNonOwnedProjectMemberships()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("target-user", "target@test.com", "target", "Target User");
            appDb.Users.Add(user);

            var memberProject = new Project("Member Project", "Description", "owner-user");
            memberProject.AddMember("target-user");

            kanbanDb.Projects.Add(memberProject);
            await appDb.SaveChangesAsync();
            await kanbanDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.DeactivateUserAsync("target-user", CancellationToken.None);

            var revokedMembership = memberProject.Members.Single(m => m.UserId == "target-user");

            revokedMembership.IsActive.Should().BeFalse();
            revokedMembership.LeftAt.Should().NotBeNull();
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldRejectActiveProjectOwnerInsideAuthoritativeWorkflow()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("target-user", "target@test.com", "target", "Target User");
            var ownedProject = new Project("Owned Project", "Description", "target-user");
            appDb.Users.Add(user);
            kanbanDb.Projects.Add(ownedProject);
            await appDb.SaveChangesAsync();
            await kanbanDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var act = () => service.DeactivateUserAsync("target-user", CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Owned Project*");
            user.IsActive.Should().BeTrue();
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldRevokeMemberships_WhenUserIsAlreadyInactive()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            appDb.Users.Add(CreateUser("target-user", "target@test.com", "target", "Target User", isActive: false));

            var memberProject = new Project("Member Project", "Description", "owner-user");
            memberProject.AddMember("target-user");

            kanbanDb.Projects.Add(memberProject);
            await appDb.SaveChangesAsync();
            await kanbanDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.DeactivateUserAsync("target-user", CancellationToken.None);

            var revokedMembership = memberProject.Members.Single(m => m.UserId == "target-user");
            revokedMembership.IsActive.Should().BeFalse();
            revokedMembership.LeftAt.Should().NotBeNull();
        }

        [Fact]
        public async Task ReactivateUserAsync_ShouldMarkUserActive()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new AppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("target-user", "target@test.com", "target", "Target User", isActive: false);
            appDb.Users.Add(user);
            await appDb.SaveChangesAsync();

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.ReactivateUserAsync("target-user", CancellationToken.None);

            user.IsActive.Should().BeTrue();
            user.DeactivatedAt.Should().BeNull();
        }

        [Fact]
        public async Task ReactivateUserAsync_ShouldSucceedWithoutSave_WhenUserIsAlreadyActive()
        {
            var appOptions = NewAppOptions();
            var kanbanOptions = NewKanbanOptions();

            await using var appDb = new SaveCountingAppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var user = CreateUser("target-user", "target@test.com", "target", "Target User");
            appDb.Users.Add(user);
            await appDb.SaveChangesAsync();
            var updatedAt = user.UpdatedAt;

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            await service.ReactivateUserAsync("target-user", CancellationToken.None);

            user.IsActive.Should().BeTrue();
            user.DeactivatedAt.Should().BeNull();
            user.UpdatedAt.Should().Be(updatedAt);
            appDb.SaveChangesAsyncCallCount.Should().Be(1);
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldTranslateSerializationFailure_ToConcurrencyException()
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var appOptions = NewSqliteAppOptions(connection);
            var kanbanOptions = NewKanbanOptions();

            await using (var seedDb = new AppDbContext(appOptions))
            {
                await seedDb.Database.EnsureCreatedAsync();
                seedDb.Users.Add(CreateUser("target-user", "target@test.com", "target", "Target User"));
                await seedDb.SaveChangesAsync();
            }

            await using var appDb = new SerializationFailureThrowingAppDbContext(appOptions);
            await using var kanbanDb = new KanbanDbContext(kanbanOptions);

            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var act = () => service.DeactivateUserAsync("target-user", CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("User deactivation was interrupted by another concurrent request.");
        }
        private sealed record CurrentUser(string UserId) : KanbanCore.Application.Common.Abstractions.ICurrentUser;
    }
}
