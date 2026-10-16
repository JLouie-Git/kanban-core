using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KanbanCore.IntegrationTests.Services
{
    public sealed class AuthServiceTests : IntegrationTestBase
    {
        public AuthServiceTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_Should_Create_User_And_Assign_User_Role()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);
                var roleManager = CreateRoleManager(db);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var request = new RegisterRequest(
                    Email: "newuser@example.com",
                    Username: "newuser",
                    Password: "Password123!"
                );

                userId = await service.CreateUserWithDefaultRoleAsync(request);
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);

                var user = await userManager.FindByIdAsync(userId);
                user.Should().NotBeNull();
                user!.Email.Should().Be("newuser@example.com");
                user.UserName.Should().Be("newuser");

                var roles = await userManager.GetRolesAsync(user);
                roles.Should().ContainSingle()
                    .Which.Should().Be(ApplicationUserRoles.User);
            }
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_Should_Create_Default_User_Role_When_Missing()
        {
            await using var db = CreateAppDbContext();

            var userManager = CreateUserManager(db);
            var roleManager = CreateRoleManager(db);
            var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

            var request = new RegisterRequest(
                Email: "rolecreate@example.com",
                Username: "rolecreateuser",
                Password: "Password123!"
            );

            await service.CreateUserWithDefaultRoleAsync(request);

            var roleExists = await roleManager.RoleExistsAsync(ApplicationUserRoles.User);
            roleExists.Should().BeTrue();
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_Should_Return_UserInfo_When_Login_By_Email_Is_Valid()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "emailuser",
                    Email = "emailuser@example.com"
                };
                user.SetDisplayName("Email User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var request = new LoginRequest("emailuser@example.com", "Password123!");

                var result = await service.VerifyLoginCredentialsAsync(request);

                result.Should().NotBeNull();
                result.Id.Should().Be(userId);
                result.Email.Should().Be("emailuser@example.com");
                result.UserName.Should().Be("emailuser");
            }
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_Should_Return_UserInfo_When_Login_By_Username_Is_Valid()
        {
            string userId;

            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "usernameuser",
                    Email = "usernameuser@example.com"
                };
                user.SetDisplayName("Username User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();

                userId = user.Id;
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var request = new LoginRequest("usernameuser", "Password123!");

                var result = await service.VerifyLoginCredentialsAsync(request);

                result.Should().NotBeNull();
                result.Id.Should().Be(userId);
                result.Email.Should().Be("usernameuser@example.com");
                result.UserName.Should().Be("usernameuser");
            }
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_Should_Throw_When_User_Does_Not_Exist()
        {
            await using var db = CreateAppDbContext();

            var userManager = CreateUserManager(db);
            var roleManager = CreateRoleManager(db);
            var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

            var request = new LoginRequest("missing@example.com", "Password123!");

            var act = async () => await service.VerifyLoginCredentialsAsync(request);

            await act.Should().ThrowAsync<InvalidCredentialsException>()
                .WithMessage("Invalid credentials.");
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_Should_Throw_When_Password_Is_Wrong()
        {
            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "wrongpassworduser",
                    Email = "wrongpassword@example.com"
                };
                user.SetDisplayName("Wrong Password User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var request = new LoginRequest("wrongpassword@example.com", "WrongPassword123!");

                var act = async () => await service.VerifyLoginCredentialsAsync(request);

                await act.Should().ThrowAsync<InvalidCredentialsException>()
                    .WithMessage("Invalid credentials.");
            }
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_Should_Throw_When_User_Is_Deactivated()
        {
            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "inactiveuser",
                    Email = "inactiveuser@example.com"
                };
                user.SetDisplayName("Inactive User");
                user.Deactivate();

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var request = new LoginRequest("inactiveuser@example.com", "Password123!");

                var act = async () => await service.VerifyLoginCredentialsAsync(request);

                await act.Should().ThrowAsync<InvalidCredentialsException>()
                    .WithMessage("Invalid credentials.");
            }
        }

        [Fact]
        public async Task UsernameExistAsync_Should_Return_True_When_Username_Exists()
        {
            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "existinguser",
                    Email = "existinguser@example.com"
                };
                user.SetDisplayName("Existing User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var result = await service.UsernameExistAsync("existinguser");

                result.Should().BeTrue();
            }
        }

        [Fact]
        public async Task UsernameExistAsync_Should_Return_False_When_Username_Does_Not_Exist()
        {
            await using var db = CreateAppDbContext();

            var userManager = CreateUserManager(db);
            var roleManager = CreateRoleManager(db);
            var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

            var result = await service.UsernameExistAsync("missinguser");

            result.Should().BeFalse();
        }

        [Fact]
        public async Task EmailExistAsync_Should_Return_True_When_Email_Exists()
        {
            await using (var db = CreateAppDbContext())
            {
                var userManager = CreateUserManager(db);

                var user = new ApplicationUser
                {
                    UserName = "emailcheckuser",
                    Email = "emailcheck@example.com"
                };
                user.SetDisplayName("Email Check User");

                var createResult = await userManager.CreateAsync(user, "Password123!");
                createResult.Succeeded.Should().BeTrue();
            }

            await using (var verifyDb = CreateAppDbContext())
            {
                var userManager = CreateUserManager(verifyDb);
                var roleManager = CreateRoleManager(verifyDb);
                var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

                var result = await service.EmailExistAsync("emailcheck@example.com");

                result.Should().BeTrue();
            }
        }

        [Fact]
        public async Task EmailExistAsync_Should_Return_False_When_Email_Does_Not_Exist()
        {
            await using var db = CreateAppDbContext();

            var userManager = CreateUserManager(db);
            var roleManager = CreateRoleManager(db);
            var service = new AuthService(userManager, roleManager, new SecurityEventLogger(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

            var result = await service.EmailExistAsync("missing@example.com");

            result.Should().BeFalse();
        }

        private static UserManager<ApplicationUser> CreateUserManager(AppDbContext dbContext)
        {
            var options = Options.Create(new IdentityOptions());
            var store = new ApplicationUserStore(dbContext, Options.Create(new AccountLockoutOptions()), options);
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

        private static RoleManager<IdentityRole> CreateRoleManager(AppDbContext dbContext)
        {
            var store = new RoleStore<IdentityRole, AppDbContext, string>(dbContext);

            var roleValidators = new List<IRoleValidator<IdentityRole>>
            {
                new RoleValidator<IdentityRole>()
            };

            var normalizer = new UpperInvariantLookupNormalizer();
            var errors = new IdentityErrorDescriber();
            var logger = new LoggerFactory().CreateLogger<RoleManager<IdentityRole>>();

            return new RoleManager<IdentityRole>(
                store,
                roleValidators,
                normalizer,
                errors,
                logger);
        }
    }
}
