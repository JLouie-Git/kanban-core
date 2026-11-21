using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Npgsql;

namespace KanbanCore.IntegrationTests.Services
{
    public sealed class UserServiceTests : IntegrationTestBase
    {
        public UserServiceTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task GetUserAccountStatisticsAsync_ShouldReturnZerosWhenThereAreNoAccounts()
        {
            await using var kanbanDb = CreateKanbanDbContext();
            await using var appDb = CreateAppDbContext();
            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

            var statistics = await service.GetUserAccountStatisticsAsync(CancellationToken.None);

            statistics.Should().Be(new UserAccountStatisticsDto(0, 0, 0));
        }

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
                var service = new UserService(verifyKanbanDb, verifyAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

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
        public async Task GetAvailableUsersForProjectAsync_ShouldReturnUserNameWhenDisplayNameIsMissing()
        {
            await using (var appDb = CreateAppDbContext())
            {
                appDb.Users.Add(new ApplicationUser
                {
                    Id = "user-without-display-name",
                    UserName = "Grace",
                    NormalizedUserName = "GRACE",
                    Email = "grace@example.com",
                    NormalizedEmail = "GRACE@EXAMPLE.COM"
                });
                await appDb.SaveChangesAsync();
            }

            await using var kanbanDb = CreateKanbanDbContext();
            await using var verifyAppDb = CreateAppDbContext();
            var service = new UserService(kanbanDb, verifyAppDb, Options.Create(new ProjectOptions()), new CurrentUser("owner"));

            var result = await service.GetAvailableUsersForProjectAsync(
                Guid.NewGuid(), "Grace", 1, 10, CancellationToken.None);

            var user = result.Items.Should().ContainSingle().Which;
            user.DisplayName.Should().BeNull();
            user.UserName.Should().Be("Grace");
            user.Email.Should().Be("grace@example.com");
        }

        [Fact]
        public async Task GetAvailableUsersForProjectAsync_ShouldExcludeActiveMembersAndUsersAtLimit_ButIncludeAdminsAndInactiveFormerMembers()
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
                var service = new UserService(verifyKanbanDb, verifyAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

                var result = await service.GetAvailableUsersForProjectAsync(
                    targetProjectId,
                    null,
                    1,
                    10,
                    CancellationToken.None);

                result.Items.Select(x => x.Id).Should().BeEquivalentTo(new[] { "eligible-user", "former-member", "admin-user" });
            }
        }

        [Fact]
        public async Task GetAllUsersAsync_ShouldReturnPagedUsers()
        {
            await using (var appDb = CreateAppDbContext())
            {
                var now = DateTime.UtcNow;

                await SeedUserAsync(appDb, "admin-user", true, "Admin User", now.AddMinutes(-10));
                await SeedUserAsync(appDb, "user-b", true, "Bravo User", now.AddMinutes(-5));
                await SeedUserAsync(appDb, "user-a", false, "Alpha User", now);
                await SeedUserAsync(appDb, "user-c", true, "Charlie User", now.AddMinutes(-5));
            }

            await using (var verifyKanbanDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var service = new UserService(verifyKanbanDb, verifyAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

                var result = await service.GetAllUsersAsync(
                    null,
                    null,
                    1,
                    2,
                    CancellationToken.None);

                result.Page.Should().Be(1);
                result.PageSize.Should().Be(2);
                result.TotalCount.Should().Be(4);
                result.TotalPages.Should().Be(2);
                result.Items.Select(x => x.UserId).Should().Equal("user-b", "user-c");
                result.Items.Select(x => x.IsActive).Should().Equal(true, true);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UserSearch_ShouldRequireAllTermsAcrossIdentityFields(bool useLookup)
        {
            await using var appDb = CreateAppDbContext();
            await SeedUserAsync(appDb, "target-match", true, "Bravo User");
            await SeedUserAsync(appDb, "target-only", true, "Charlie User");
            await SeedUserAsync(appDb, "other-user", true, "Bravo User");
            await SeedUserAsync(appDb, "target-inactive", false, "Bravo User");

            await using var kanbanDb = CreateKanbanDbContext();
            var service = new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));
            const string search = "  TaRgEt   bRaVo  ";

            if (useLookup)
            {
                var result = await service.GetUserLookupAsync(search, 1, 10, CancellationToken.None);
                result.TotalCount.Should().Be(1);
                result.Items.Select(user => user.Id).Should().Equal("target-match");
            }
            else
            {
                var result = await service.GetAllUsersAsync(search, true, 1, 10, CancellationToken.None);
                result.TotalCount.Should().Be(1);
                result.Items.Select(user => user.UserId).Should().Equal("target-match");
            }
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldMarkUserInactive()
        {
            await using (var appDb = CreateAppDbContext())
            {
                await SeedUserAsync(appDb, "target-user", true, "Target User");
            }

            await using (var actionKanbanDb = CreateKanbanDbContext())
            await using (var actionAppDb = CreateAppDbContext())
            {
                var service = new UserService(actionKanbanDb, actionAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

                var accountDeactivated = await service.DeactivateUserAsync("target-user", CancellationToken.None);
                accountDeactivated.Should().BeTrue();
            }

            await using (var verifyAppDb = CreateAppDbContext())
            {
                var user = await verifyAppDb.Users.SingleAsync(x => x.Id == "target-user");

                user.IsActive.Should().BeFalse();
                user.DeactivatedAt.Should().NotBeNull();
            }
        }

        [Fact]
        public async Task ReactivateUserAsync_ShouldMarkUserActive()
        {
            await using (var appDb = CreateAppDbContext())
            {
                await SeedUserAsync(appDb, "target-user", false, "Target User");
            }

            await using (var actionKanbanDb = CreateKanbanDbContext())
            await using (var actionAppDb = CreateAppDbContext())
            {
                var service = new UserService(actionKanbanDb, actionAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

                (await service.ReactivateUserAsync("target-user", CancellationToken.None)).Should().BeTrue();
            }

            await using (var verifyAppDb = CreateAppDbContext())
            {
                var user = await verifyAppDb.Users.SingleAsync(x => x.Id == "target-user");

                user.IsActive.Should().BeTrue();
                user.DeactivatedAt.Should().BeNull();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ReactivateUserAsync_ShouldNotClaimAnotherRequestsTransition(bool trackInactiveUser)
        {
            await using (var seedDb = CreateAppDbContext())
                await SeedUserAsync(seedDb, "target-user", false);

            await using var firstApp = CreateAppDbContext();
            await using var firstKanban = CreateKanbanDbContext();
            await using var secondApp = CreateAppDbContext();
            await using var secondKanban = CreateKanbanDbContext();
            var first = new UserService(firstKanban, firstApp, Options.Create(new ProjectOptions()), new CurrentUser("admin"));
            var second = new UserService(secondKanban, secondApp, Options.Create(new ProjectOptions()), new CurrentUser("admin"));
            (await second.GetUserStatusAsync("target-user", CancellationToken.None))!.IsActive.Should().BeFalse();
            if (trackInactiveUser)
                await secondApp.Users.SingleAsync(u => u.Id == "target-user");

            (await first.ReactivateUserAsync("target-user", CancellationToken.None)).Should().BeTrue();

            if (trackInactiveUser)
            {
                var competingSave = () => second.ReactivateUserAsync("target-user", CancellationToken.None);
                await competingSave.Should().ThrowAsync<ConcurrencyException>();
            }
            else
            {
                (await second.ReactivateUserAsync("target-user", CancellationToken.None)).Should().BeFalse();
            }

            await using var verification = CreateAppDbContext();
            (await verification.Users.SingleAsync(u => u.Id == "target-user")).IsActive.Should().BeTrue();
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldSucceed_WhenAdminIsAlreadyInactive()
        {
            await using (var appDb = CreateAppDbContext())
            {
                await SeedRoleAsync(appDb, ApplicationUserRoles.Admin, "role-admin");
                await SeedUserAsync(appDb, "inactive-admin", false, "Inactive Admin");

                appDb.UserRoles.Add(new IdentityUserRole<string>
                {
                    UserId = "inactive-admin",
                    RoleId = "role-admin"
                });

                await appDb.SaveChangesAsync();
            }

            await using (var actionKanbanDb = CreateKanbanDbContext())
            await using (var actionAppDb = CreateAppDbContext())
            {
                var service = new UserService(actionKanbanDb, actionAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));

                var accountDeactivated = await service.DeactivateUserAsync("inactive-admin", CancellationToken.None);
                accountDeactivated.Should().BeFalse();
            }
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldReportChange_WhenReactivatedAfterInitialStatusRead()
        {
            await using (var seedDb = CreateAppDbContext())
                await SeedUserAsync(seedDb, "target-user", false);

            await using var actionAppDb = CreateAppDbContext();
            await using var actionKanbanDb = CreateKanbanDbContext();
            var service = new UserService(actionKanbanDb, actionAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"));
            var initialStatus = await service.GetUserStatusAsync("target-user", CancellationToken.None);
            initialStatus!.IsActive.Should().BeFalse();

            // A separate request commits reactivation after the handler's status
            // read, but before the authoritative deactivation transaction begins.
            await using (var otherAppDb = CreateAppDbContext())
            await using (var otherKanbanDb = CreateKanbanDbContext())
                await new UserService(otherKanbanDb, otherAppDb, Options.Create(new ProjectOptions()), new CurrentUser("admin")).ReactivateUserAsync("target-user", CancellationToken.None);

            var accountDeactivated = await service.DeactivateUserAsync("target-user", CancellationToken.None);

            accountDeactivated.Should().BeTrue();
            await using var verifyDb = CreateAppDbContext();
            (await verifyDb.Users.SingleAsync(u => u.Id == "target-user")).IsActive.Should().BeFalse();
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public async Task DeactivateUserAsync_ShouldPreserveOutcome_WhenCommitFails(
            bool initiallyActive, bool failureAfterCommit)
        {
            await using (var seedDb = CreateAppDbContext())
            {
                await SeedUserAsync(seedDb, "target-user", initiallyActive);
                seedDb.RefreshTokens.Add(new RefreshToken
                {
                    Id = Guid.NewGuid(), UserId = "target-user", TokenHash = "test-token-hash",
                    CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(1)
                });
                await seedDb.SaveChangesAsync();
            }

            var failure = new CommitFailureInterceptor(failureAfterCommit);
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
                .AddInterceptors(failure).Options;
            await using var appDb = new AppDbContext(options);
            await using var kanbanDb = CreateKanbanDbContext();

            var changed = await new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin")).DeactivateUserAsync("target-user", CancellationToken.None);

            changed.Should().Be(initiallyActive);
            var commitVerified = failureAfterCommit && initiallyActive;
            failure.CommitAttempts.Should().Be(commitVerified ? 1 : 2);
            failure.CompletedCommits.Should().Be(failureAfterCommit && !initiallyActive ? 2 : 1);
            await using var verification = CreateAppDbContext();
            (await verification.Users.SingleAsync(u => u.Id == "target-user")).IsActive.Should().BeFalse();
            (await verification.RefreshTokens.SingleAsync()).RevokedAt.Should().NotBeNull();
            (await verification.AccountActivities.CountAsync()).Should().Be(initiallyActive ? 1 : 0);
        }

        [Fact]
        public async Task DeactivateUserAsync_ShouldPreserveCommitEvidence_WhenAnotherRequestFindsAccountInactive()
        {
            await using (var seedDb = CreateAppDbContext())
                await SeedUserAsync(seedDb, "target-user", true);

            var secondRequestRan = false;
            var failure = new CommitFailureInterceptor(failureAfterCommit: true, afterCommit: async () =>
            {
                await using var otherApp = CreateAppDbContext();
                await using var otherKanban = CreateKanbanDbContext();
                var originalStamp = await otherApp.Users.AsNoTracking()
                    .Where(u => u.Id == "target-user").Select(u => u.ConcurrencyStamp).SingleAsync();

                var otherChanged = await new UserService(otherKanban, otherApp, Options.Create(new ProjectOptions()), new CurrentUser("admin"))
                    .DeactivateUserAsync("target-user", CancellationToken.None);

                otherChanged.Should().BeFalse();
                var retainedStamp = await otherApp.Users.AsNoTracking()
                    .Where(u => u.Id == "target-user").Select(u => u.ConcurrencyStamp).SingleAsync();
                retainedStamp.Should().Be(originalStamp);
                secondRequestRan = true;
            });
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
                .AddInterceptors(failure).Options;
            await using var appDb = new AppDbContext(options);
            await using var kanbanDb = CreateKanbanDbContext();

            var changed = await new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin"))
                .DeactivateUserAsync("target-user", CancellationToken.None);

            secondRequestRan.Should().BeTrue();
            changed.Should().BeTrue();
            failure.CommitAttempts.Should().Be(1);
            failure.CompletedCommits.Should().Be(1);
            await using var verification = CreateAppDbContext();
            (await verification.Users.SingleAsync(u => u.Id == "target-user")).IsActive.Should().BeFalse();
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task ReactivateUserAsync_ShouldPreserveOutcome_AfterCommitFailure(bool initiallyActive, bool failureAfterCommit)
        {
            await using (var seedDb = CreateAppDbContext())
                await SeedUserAsync(seedDb, "target-user", initiallyActive);

            var failure = new CommitFailureInterceptor(failureAfterCommit, afterCommit: async () =>
            {
                // An idempotent request must not overwrite the original commit evidence.
                await using var otherApp = CreateAppDbContext();
                await using var otherKanban = CreateKanbanDbContext();
                (await new UserService(otherKanban, otherApp, Options.Create(new ProjectOptions()), new CurrentUser("admin")).ReactivateUserAsync("target-user", CancellationToken.None))
                    .Should().BeFalse();
            });
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
                .AddInterceptors(failure).Options;
            await using var appDb = new AppDbContext(options);
            await using var kanbanDb = CreateKanbanDbContext();

            var changed = await new UserService(kanbanDb, appDb, Options.Create(new ProjectOptions()), new CurrentUser("admin")).ReactivateUserAsync("target-user", CancellationToken.None);

            changed.Should().Be(!initiallyActive);
            failure.CommitAttempts.Should().Be(failureAfterCommit && !initiallyActive ? 1 : 2);
            failure.CompletedCommits.Should().Be(failureAfterCommit && initiallyActive ? 2 : 1);
            await using var verification = CreateAppDbContext();
            var persisted = await verification.Users.SingleAsync(u => u.Id == "target-user");
            persisted.IsActive.Should().BeTrue();
            persisted.DeactivatedAt.Should().BeNull();
            (await verification.AccountActivities.CountAsync()).Should().Be(initiallyActive ? 0 : 1);
        }

        private sealed record CurrentUser(string UserId) : KanbanCore.Application.Common.Abstractions.ICurrentUser;

        private sealed class CommitFailureInterceptor : DbTransactionInterceptor
        {
            private bool _armed = true;

            private readonly bool _failureAfterCommit;
            private readonly Func<Task>? _afterCommit;

            public CommitFailureInterceptor(bool failureAfterCommit, Func<Task>? afterCommit = null)
            {
                _failureAfterCommit = failureAfterCommit;
                _afterCommit = afterCommit;
            }

            public int CommitAttempts { get; private set; }
            public int CompletedCommits { get; private set; }

            public override ValueTask<InterceptionResult> TransactionCommittingAsync(
                DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
                CancellationToken cancellationToken = default)
            {
                CommitAttempts++;
                if (_armed && !_failureAfterCommit)
                {
                    _armed = false;
                    throw new NpgsqlException("Simulated failure before commit.", new IOException());
                }
                return ValueTask.FromResult(result);
            }

            public override async Task TransactionCommittedAsync(
                DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                CompletedCommits++;
                if (_armed && _failureAfterCommit)
                {
                    _armed = false;
                    if (_afterCommit is not null)
                        await _afterCommit();
                    throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
                }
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
            string? displayName = null,
            DateTime? updatedAt = null)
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

            if (updatedAt.HasValue)
            {
                typeof(ApplicationUser)
                    .GetProperty(nameof(ApplicationUser.UpdatedAt))!
                    .SetValue(user, updatedAt.Value);
            }

            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
    }
}
