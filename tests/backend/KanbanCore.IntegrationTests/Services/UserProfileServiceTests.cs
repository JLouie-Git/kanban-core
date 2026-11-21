using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Services
{
    public sealed class UserProfileServiceTests : IntegrationTestBase
    {
        public UserProfileServiceTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task RefreshTokenReplay_ShouldRevokeActiveReplacementChain()
        {
            await using var db = CreateAppDbContext();
            var userManager = CreateUserManager(db);
            var user = new ApplicationUser
            {
                UserName = "refresh-family-user",
                Email = "refresh-family@example.com"
            };
            user.SetDisplayName("Refresh Family User");
            (await userManager.CreateAsync(user, "Password123!"))
                .Succeeded.Should().BeTrue();

            var service = new RefreshTokenService(db, new StubJwtTokenService(), userManager,
                Options.Create(new RefreshTokenOptions()), new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

            var original = await service.CreateAsync(user.Id);
            var firstRotation = await service.RotateAsync(original);
            var secondRotation = await service.RotateAsync(firstRotation.RefreshToken!);

            var replay = () => service.RotateAsync(original);
            await replay.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");

            var rotateLatest = () => service.RotateAsync(secondRotation.RefreshToken!);
            await rotateLatest.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("Invalid refresh token.");
            (await db.RefreshTokens.CountAsync(token =>
                token.UserId == user.Id &&
                token.RevokedAt == null &&
                token.ExpiresAt > DateTime.UtcNow)).Should().Be(0);
        }

        private sealed class StubJwtTokenService : IJwtTokenService
        {
            public Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName,
                IEnumerable<string> roles, string securityStamp) => CreateTokenAsync(userId, email, userName, roles);

            public Task<AuthResponse> CreateTokenAsync(
                string userId,
                string email,
                string userName,
                IEnumerable<string> roles)
                => Task.FromResult(new AuthResponse(
                    "access-token",
                    DateTime.UtcNow.AddMinutes(5)));
        }

        [Fact]
        public async Task GetByIdAsync_Should_Return_Profile()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "testuser",
                    Email = "test@example.com",
                    PhoneNumber = "09171234567"
                };
                user.SetDisplayName("Test User");

                var result = await userManager.CreateAsync(user, "Password123!");
                result.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var result = await service.GetByIdAsync(userId, CancellationToken.None);

                result.Should().NotBeNull();
                result.Email.Should().Be("test@example.com");
                result.UserName.Should().Be("testuser");
                result.DisplayName.Should().Be("Test User");
                result.PhoneNumber.Should().Be("09171234567");
                result.ConcurrencyStamp.Should().NotBeNullOrWhiteSpace();
            }
        }

        [Fact]
        public async Task GetByIdAsync_Should_Throw_When_User_Not_Found()
        {
            await using var db = CreateAppDbContext();
            var userManager = CreateUserManager(db);
            var service = new UserProfileService(userManager, db);

            var act = async () => await service.GetByIdAsync("missing-user", CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_Should_Update_Profile()
        {
            string userId;
            string concurrencyStamp;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "olduser",
                    Email = "old@example.com",
                    PhoneNumber = "09170000000",
                    EmailConfirmed = true,
                    PhoneNumberConfirmed = true
                };
                user.SetDisplayName("Old Name");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
                concurrencyStamp = user.ConcurrencyStamp!;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new UpdateMyProfileRequest(
                    UserName: "newuser",
                    DisplayName: "New Name",
                    PhoneNumber: "09179999999",
                    ConcurrencyStamp: concurrencyStamp
                );

                await service.UpdateProfileByIdAsync(request, userId, CancellationToken.None);
            }

            await using (var assertDb = CreateAppDbContext())
            {
                var updated = await assertDb.Users.SingleAsync(x => x.Id == userId);

                updated.Email.Should().Be("old@example.com");
                updated.NormalizedEmail.Should().Be("OLD@EXAMPLE.COM");
                updated.EmailConfirmed.Should().BeTrue();

                updated.UserName.Should().Be("newuser");
                updated.NormalizedUserName.Should().Be("NEWUSER");

                updated.DisplayName.Should().Be("New Name");

                updated.PhoneNumber.Should().Be("09179999999");
                updated.PhoneNumberConfirmed.Should().BeFalse();

                updated.ConcurrencyStamp.Should().NotBe(concurrencyStamp);
            }
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_Should_Throw_When_User_Not_Found()
        {
            await using var db = CreateAppDbContext();
            var userManager = CreateUserManager(db);
            var service = new UserProfileService(userManager, db);

            var request = new UpdateMyProfileRequest(
                UserName: "newuser",
                DisplayName: "New Name",
                PhoneNumber: "09179999999",
                ConcurrencyStamp: Guid.NewGuid().ToString()
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, "missing-user", CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task ChangeMyEmailAsync_Should_Update_UpdatedAt_When_Only_Email_Changes()
        {
            string userId;
            string concurrencyStamp;
            DateTime updatedAtBefore;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "sameuser",
                    Email = "same@example.com",
                    PhoneNumber = "09170000000"
                };
                user.SetDisplayName("Same Name");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
                concurrencyStamp = user.ConcurrencyStamp!;
                updatedAtBefore = user.UpdatedAt;
            }

            await Task.Delay(10);

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest(Email: "updated@example.com", CurrentPassword: "Password123!",
                    ConcurrencyStamp: concurrencyStamp
                );

                await service.ChangeMyEmailAsync(request, userId, CancellationToken.None);
            }

            await using (var assertDb = CreateAppDbContext())
            {
                var updated = await assertDb.Users.SingleAsync(x => x.Id == userId);
                updated.UpdatedAt.Should().BeAfter(updatedAtBefore);
            }
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_Should_Throw_When_User_Is_Deactivated()
        {
            string userId;
            string concurrencyStamp;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "inactiveuser",
                    Email = "inactive@example.com"
                };
                user.SetDisplayName("Inactive User");
                user.Deactivate();

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
                concurrencyStamp = user.ConcurrencyStamp!;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new UpdateMyProfileRequest(
                    UserName: "newuser",
                    DisplayName: "New Name",
                    PhoneNumber: "09179999999",
                    ConcurrencyStamp: concurrencyStamp
                );

                var act = async () => await service.UpdateProfileByIdAsync(request, userId, CancellationToken.None);

                await act.Should().ThrowAsync<UnauthorizedAccessException>()
                    .WithMessage("Your account is deactivated and cannot perform this action.");
            }
        }

        [Fact]
        public async Task ChangeMyEmailAsync_Should_Throw_Conflict_When_Email_Is_Already_Taken()
        {
            string user1Id;
            string user1ConcurrencyStamp;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user1 = new ApplicationUser
                {
                    UserName = "user1",
                    Email = "user1@example.com"
                };
                user1.SetDisplayName("User One");

                var user2 = new ApplicationUser
                {
                    UserName = "user2",
                    Email = "user2@example.com"
                };
                user2.SetDisplayName("User Two");

                (await userManager.CreateAsync(user1, "Password123!")).Succeeded.Should().BeTrue();
                (await userManager.CreateAsync(user2, "Password123!")).Succeeded.Should().BeTrue();

                user1Id = user1.Id;
                user1ConcurrencyStamp = user1.ConcurrencyStamp!;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest(Email: "user2@example.com", CurrentPassword: "Password123!",
                    ConcurrencyStamp: user1ConcurrencyStamp
                );

                var act = async () => await service.ChangeMyEmailAsync(request, user1Id, CancellationToken.None);

                await act.Should().ThrowAsync<ConflictException>()
                    .WithMessage("Email is already taken.");
            }
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_Should_Throw_Conflict_When_UserName_Is_Already_Taken()
        {
            string user1Id;
            string user1ConcurrencyStamp;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user1 = new ApplicationUser
                {
                    UserName = "user1",
                    Email = "user1@example.com"
                };
                user1.SetDisplayName("User One");

                var user2 = new ApplicationUser
                {
                    UserName = "user2",
                    Email = "user2@example.com"
                };
                user2.SetDisplayName("User Two");

                (await userManager.CreateAsync(user1, "Password123!")).Succeeded.Should().BeTrue();
                (await userManager.CreateAsync(user2, "Password123!")).Succeeded.Should().BeTrue();

                user1Id = user1.Id;
                user1ConcurrencyStamp = user1.ConcurrencyStamp!;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new UpdateMyProfileRequest(
                    UserName: "user2",
                    DisplayName: "Updated User One",
                    PhoneNumber: "",
                    ConcurrencyStamp: user1ConcurrencyStamp
                );

                var act = async () => await service.UpdateProfileByIdAsync(request, user1Id, CancellationToken.None);

                await act.Should().ThrowAsync<ConflictException>()
                    .WithMessage("Username is already taken.");
            }
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_Should_Throw_ConcurrencyException_When_ConcurrencyStamp_Is_Stale()
        {
            string userId;
            string staleConcurrencyStamp;

            await using (var seedDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(seedDb);

                var user = new ApplicationUser
                {
                    UserName = "concurrencyuser",
                    Email = "concurrency@example.com"
                };
                user.SetDisplayName("Concurrency User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
                staleConcurrencyStamp = user.ConcurrencyStamp!;
            }

            await using (var db1 = CreateAppDbContext())
            await using (var db2 = CreateAppDbContext())
            {
                var userManager1 = CreateUserManager(db1);
                var userManager2 = CreateUserManager(db2);

                var service1 = new UserProfileService(userManager1, db1);
                var service2 = new UserProfileService(userManager2, db2);

                var request1 = new UpdateMyProfileRequest(
                    UserName: "concurrencyuser",
                    DisplayName: "Updated Once",
                    PhoneNumber: "",
                    ConcurrencyStamp: staleConcurrencyStamp
                );

                await service1.UpdateProfileByIdAsync(request1, userId, CancellationToken.None);

                var request2 = new UpdateMyProfileRequest(
                    UserName: "concurrencyuser",
                    DisplayName: "Updated Twice",
                    PhoneNumber: "",
                    ConcurrencyStamp: staleConcurrencyStamp
                );

                var act = async () => await service2.UpdateProfileByIdAsync(request2, userId, CancellationToken.None);

                await act.Should().ThrowAsync<ConcurrencyException>()
                    .WithMessage("User was modified by another request.");
            }
        }

        [Fact]
        public async Task ChangeMyEmail_RejectsPasswordChangeAfterPasswordWasChecked()
        {
            await using var db = CreateAppDbContext();
            var realUsers = CreateUserManager(db);
            var user = new ApplicationUser { UserName = "emailrace", Email = "original@example.test", EmailConfirmed = true };
            (await realUsers.CreateAsync(user, "Password123!")).Succeeded.Should().BeTrue();
            var stamp = user.ConcurrencyStamp!;
            using var users = new PasswordCheckedUserManager(db, async () =>
            {
                await using var otherDb = CreateAppDbContext();
                var otherUsers = CreateUserManager(otherDb);
                var otherUser = (await otherUsers.FindByIdAsync(user.Id))!;
                (await otherUsers.ChangePasswordAsync(otherUser, "Password123!", "ChangedPassword123!")).Succeeded.Should().BeTrue();
            });
            var service = new UserProfileService(users, db);
            var act = () => service.ChangeMyEmailAsync(
                new KanbanCore.Application.Features.Me.ChangeEmail.ChangeMyEmailRequest("next@example.test", "Password123!", stamp),
                user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ConcurrencyException>();
            await using var verifyDb = CreateAppDbContext();
            var stored = await verifyDb.Users.SingleAsync(u => u.Id == user.Id);
            stored.Email.Should().Be("original@example.test");
            stored.EmailConfirmed.Should().BeTrue();
        }

        [Fact]
        public async Task ChangeMyPassword_Should_Change_Password()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "changepassuser",
                    Email = "changepass@example.com"
                };
                user.SetDisplayName("Change Password User");

                var createResult = await userManager.CreateAsync(user, "OldPassword123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
                db.RefreshTokens.Add(new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    TokenHash = "password-change-refresh-token",
                    CreatedAt = DateTime.UtcNow.AddDays(-1),
                    ExpiresAt = DateTime.UtcNow.AddDays(1)
                });
                await db.SaveChangesAsync();
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new ChangeMyPasswordRequest(
                    "OldPassword123!",
                    "NewPassword123!"
                );

                await service.ChangeMyPasswordAsync(request, userId, CancellationToken.None);

                var user = await userManager.FindByIdAsync(userId);
                user.Should().NotBeNull();

                (await userManager.CheckPasswordAsync(user!, "OldPassword123!")).Should().BeFalse();
                (await userManager.CheckPasswordAsync(user!, "NewPassword123!")).Should().BeTrue();
                var refreshToken = await verifyDb.RefreshTokens
                    .SingleAsync(token => token.UserId == userId);
                refreshToken.RevokedAt.Should().NotBeNull();
            }
        }

        [Fact]
        public async Task ChangeMyPassword_Should_Throw_When_CurrentPassword_Is_Wrong()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "wrongpassuser",
                    Email = "wrongpass@example.com"
                };
                user.SetDisplayName("Wrong Pass User");

                var createResult = await userManager.CreateAsync(user, "OldPassword123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new ChangeMyPasswordRequest(
                    "WrongPassword123!",
                    "NewPassword123!"
                );

                var act = async () => await service.ChangeMyPasswordAsync(request, userId, CancellationToken.None);

                await act.Should().ThrowAsync<ArgumentException>()
                    .WithMessage("Current password is incorrect");
            }
        }

        [Fact]
        public async Task ChangeMyPassword_Should_Throw_When_NewPassword_Is_Same_As_Current()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "samepassuser",
                    Email = "samepass@example.com"
                };
                user.SetDisplayName("Same Pass User");

                var createResult = await userManager.CreateAsync(user, "SamePassword123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new ChangeMyPasswordRequest(
                    "SamePassword123!",
                    "SamePassword123!"
                );

                var act = async () => await service.ChangeMyPasswordAsync(request, userId, CancellationToken.None);

                await act.Should().ThrowAsync<ArgumentException>()
                    .WithMessage("New password must be different from the current password.");
            }
        }

        [Fact]
        public async Task ChangeMyPassword_Should_Throw_When_User_Is_Deactivated()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "inactivepassuser",
                    Email = "inactivepass@example.com"
                };
                user.SetDisplayName("Inactive Password User");
                user.Deactivate();

                var createResult = await userManager.CreateAsync(user, "OldPassword123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var request = new ChangeMyPasswordRequest(
                    "OldPassword123!",
                    "NewPassword123!"
                );

                var act = async () => await service.ChangeMyPasswordAsync(request, userId, CancellationToken.None);

                await act.Should().ThrowAsync<UnauthorizedAccessException>()
                    .WithMessage("Your account is deactivated and cannot perform this action.");
            }
        }

        [Fact]
        public async Task GetUserRolesAsync_Should_Return_User_Roles()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "roleuser",
                    Email = "roleuser@example.com"
                };
                user.SetDisplayName("Role User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                var roleStore = db.Set<IdentityRole>();
                roleStore.Add(new IdentityRole{Name = "Admin", NormalizedName = "ADMIN"});
                roleStore.Add(new IdentityRole{Name = "User", NormalizedName = "USER"});
                await db.SaveChangesAsync();

                (await userManager.AddToRoleAsync(user, "Admin")).Succeeded.Should().BeTrue();
                (await userManager.AddToRoleAsync(user, "User")).Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var result = await service.GetUserRolesAsync(userId);

                result.Should().NotBeNull();
                result.Should().BeEquivalentTo(["Admin", "User"]);
            }
        }

        [Fact]
        public async Task GetUserRolesAsync_Should_Return_Empty_When_User_Has_No_Roles()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "noroleuser",
                    Email = "noroleuser@example.com"
                };
                user.SetDisplayName("No Role User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var service = new UserProfileService(userManager, verifyDb);

                var result = await service.GetUserRolesAsync(userId);

                result.Should().NotBeNull();
                result.Should().BeEmpty();
            }
        }

        [Fact]
        public async Task GetUserRolesAsync_Should_Throw_When_User_Not_Found()
        {
            await using var db = CreateAppDbContext();
            var userManager = CreateUserManager(db);
            var service = new UserProfileService(userManager, db);

            var act = async () => await service.GetUserRolesAsync("missing-user");

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        private sealed class PasswordCheckedUserManager
            : UserManager<ApplicationUser>
        {
            private readonly Func<Task> _afterPasswordChecked;

            public PasswordCheckedUserManager(AppDbContext db, Func<Task> afterPasswordChecked)
                : base(
                new UserStore<ApplicationUser, IdentityRole, AppDbContext>(db),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()), new PasswordHasher<ApplicationUser>(),
                [new UserValidator<ApplicationUser>()], [new PasswordValidator<ApplicationUser>()],
                new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
                new ServiceCollection().BuildServiceProvider(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<UserManager<ApplicationUser>>.Instance)
            {
                _afterPasswordChecked = afterPasswordChecked;
            }

            public override async Task<bool> CheckPasswordAsync(ApplicationUser user, string password)
            {
                var correct = await base.CheckPasswordAsync(user, password);
                await _afterPasswordChecked();
                return correct;
            }
        }

        private static UserManager<ApplicationUser> CreateUserManager(AppDbContext dbContext)
        {
            var store = new UserStore<ApplicationUser, IdentityRole, AppDbContext, string>(dbContext);

            var options = Options.Create(new IdentityOptions());
            var passwordHasher = new PasswordHasher<ApplicationUser>();

            var userValidators = new List<IUserValidator<ApplicationUser>>
            {
                new UserValidator<ApplicationUser>()
            };

            var passwordValidators = new List<IPasswordValidator<ApplicationUser>>
            {
                new PasswordValidator<ApplicationUser>()
            };

            var normalizer = new UpperInvariantLookupNormalizer();
            var errors = new IdentityErrorDescriber();
            var services = new ServiceCollection().BuildServiceProvider();
            var logger = new LoggerFactory().CreateLogger<UserManager<ApplicationUser>>();

            return new UserManager<ApplicationUser>(
                store,
                options,
                passwordHasher,
                userValidators,
                passwordValidators,
                normalizer,
                errors,
                services,
                logger);
        }
    }
}
