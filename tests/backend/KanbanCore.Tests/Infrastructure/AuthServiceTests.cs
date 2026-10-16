using KanbanCore.Application.Common.Abstractions;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Moq;

namespace KanbanCore.Tests.Infrastructure
{
    public class AuthServiceTests
    {
        [Fact]
        public async Task FailedPassword_ShouldRecordRejection_EvenWhenFailurePersistenceThrows()
        {
            var manager = CreateUserManagerMock();
            var user = CreateUser();
            var events = new Mock<ISecurityEventWriter>();
            manager.Setup(x => x.FindByNameAsync(user.UserName!)).ReturnsAsync(user);
            manager.Setup(x => x.SupportsUserLockout).Returns(true);
            user.LockoutEnabled = true;
            manager.Setup(x => x.CheckPasswordAsync(user, "secret-wrong-password")).ReturnsAsync(false);
            manager.Setup(x => x.AccessFailedAsync(user)).ThrowsAsync(new OperationCanceledException());
            var service = new AuthService(manager.Object, CreateRoleManagerMock().Object, events.Object);

            var attempt = () => service.VerifyLoginCredentialsAsync(new(user.UserName!, "secret-wrong-password"));
            await attempt.Should().ThrowAsync<OperationCanceledException>();

            var expected = new SecurityEvent(SecurityAction.AuthenticationFailed, SecurityOutcome.Rejected, user.Id);
            events.Verify(x => x.Write(expected), Times.Once);
            events.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldReject_WhenSuccessfulResetCannotBePersisted()
        {
            var manager = CreateUserManagerMock();
            var user = CreateUser();
            manager.Setup(x => x.SupportsUserLockout).Returns(true);
            manager.Setup(x => x.FindByNameAsync(user.UserName!)).ReturnsAsync(user);
            manager.Setup(x => x.CheckPasswordAsync(user, "Password123!")).ReturnsAsync(true);
            manager.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Failed(
                new IdentityError { Code = "ConcurrencyFailure" }));
            var service = new AuthService(manager.Object, CreateRoleManagerMock().Object, Mock.Of<ISecurityEventWriter>());

            Func<Task> attempt = async () => await service.VerifyLoginCredentialsAsync(new(user.UserName!, "Password123!"));

            await attempt.Should().ThrowAsync<InvalidCredentialsException>().WithMessage("Invalid credentials.");
            manager.Verify(x => x.UpdateAsync(user), Times.Once);
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldRejectLockedUser_WithoutCheckingPasswordOrExtendingLockout()
        {
            var manager = CreateUserManagerMock();
            var user = CreateUser();
            manager.Setup(x => x.SupportsUserLockout).Returns(true);
            manager.Setup(x => x.FindByNameAsync(user.UserName!)).ReturnsAsync(user);
            manager.Setup(x => x.IsLockedOutAsync(user)).ReturnsAsync(true);
            var service = new AuthService(manager.Object, CreateRoleManagerMock().Object, Mock.Of<ISecurityEventWriter>());

            Func<Task> attempt = async () => await service.VerifyLoginCredentialsAsync(new(user.UserName!, "Password123!"));

            await attempt.Should().ThrowAsync<InvalidCredentialsException>().WithMessage("Invalid credentials.");
            manager.Verify(x => x.CheckPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
            manager.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
        }

        private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
        {
            var store = new Mock<IUserStore<ApplicationUser>>();

            return new Mock<UserManager<ApplicationUser>>(
                store.Object,
                null!,
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                null!,
                null!,
                null!,
                null!
            );
        }

        private static Mock<RoleManager<IdentityRole>> CreateRoleManagerMock()
        {
            var store = new Mock<IRoleStore<IdentityRole>>();

            return new Mock<RoleManager<IdentityRole>>(
                store.Object,
                Array.Empty<IRoleValidator<IdentityRole>>(),
                null!,
                null!,
                null!
            );
        }

        private static ApplicationUser CreateUser(
            string email = "test@test.com",
            string username = "testuser")
        {
            return new ApplicationUser
            {
                Email = email,
                UserName = username
            };
        }

        private static void SetIsActive(ApplicationUser user, bool isActive)
        {
            var property = typeof(ApplicationUser).GetProperty(nameof(ApplicationUser.IsActive));
            property!.SetValue(user, isActive);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldCreateUserAndAddDefaultRole_WhenRoleAlreadyExists()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Success);

            roleManagerMock.Setup(x => x.RoleExistsAsync(ApplicationUserRoles.User))
                .ReturnsAsync(true);

            userManagerMock.Setup(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), ApplicationUserRoles.User))
                .ReturnsAsync(IdentityResult.Success);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.CreateUserWithDefaultRoleAsync(request);

            result.Should().NotBeNullOrWhiteSpace();

            userManagerMock.Verify(x => x.CreateAsync(
                It.Is<ApplicationUser>(u =>
                    u.Email == request.Email &&
                    u.UserName == request.Username),
                request.Password), Times.Once);

            roleManagerMock.Verify(x => x.RoleExistsAsync(ApplicationUserRoles.User), Times.Once);
            roleManagerMock.Verify(x => x.CreateAsync(It.IsAny<IdentityRole>()), Times.Never);
            userManagerMock.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), ApplicationUserRoles.User), Times.Once);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldCreateRole_WhenDefaultRoleDoesNotExist()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Success);

            roleManagerMock.Setup(x => x.RoleExistsAsync(ApplicationUserRoles.User))
                .ReturnsAsync(false);

            roleManagerMock.Setup(x => x.CreateAsync(It.Is<IdentityRole>(r => r.Name == ApplicationUserRoles.User)))
                .ReturnsAsync(IdentityResult.Success);

            userManagerMock.Setup(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), ApplicationUserRoles.User))
                .ReturnsAsync(IdentityResult.Success);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.CreateUserWithDefaultRoleAsync(request);

            result.Should().NotBeNullOrWhiteSpace();

            roleManagerMock.Verify(x => x.RoleExistsAsync(ApplicationUserRoles.User), Times.Once);
            roleManagerMock.Verify(x => x.CreateAsync(
                It.Is<IdentityRole>(r => r.Name == ApplicationUserRoles.User)), Times.Once);

            userManagerMock.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), ApplicationUserRoles.User), Times.Once);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldThrowIdentityOperationException_WhenCreateUserFails()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Description = "Email is already taken." },
                    new IdentityError { Description = "Username is already taken." }
                ));

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.CreateUserWithDefaultRoleAsync(request);

            await act.Should().ThrowAsync<IdentityOperationException>()
                .WithMessage("Email is already taken., Username is already taken.");

            roleManagerMock.Verify(x => x.RoleExistsAsync(It.IsAny<string>()), Times.Never);
            userManagerMock.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldThrowIdentityConflictException_WhenCreateUserFailsWithDuplicateIdentityError()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Code = "DuplicateEmail", Description = "Email is already taken." },
                    new IdentityError { Code = "DuplicateUserName", Description = "Username is already taken." }
                ));

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.CreateUserWithDefaultRoleAsync(request);

            await act.Should().ThrowAsync<IdentityConflictException>()
                .WithMessage("Unable to complete registration.");

            roleManagerMock.Verify(x => x.RoleExistsAsync(It.IsAny<string>()), Times.Never);
            userManagerMock.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldRollbackAndThrow_WhenCreatingDefaultRoleFails()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Success);

            roleManagerMock.Setup(x => x.RoleExistsAsync(ApplicationUserRoles.User))
                .ReturnsAsync(false);

            roleManagerMock.Setup(x => x.CreateAsync(It.Is<IdentityRole>(r => r.Name == ApplicationUserRoles.User)))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Description = "Unable to create default role." }
                ));

            userManagerMock.Setup(x => x.DeleteAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync(IdentityResult.Success);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.CreateUserWithDefaultRoleAsync(request);

            await act.Should().ThrowAsync<IdentityOperationException>()
                .WithMessage("Unable to create default role.");

            userManagerMock.Verify(x => x.DeleteAsync(It.IsAny<ApplicationUser>()), Times.Once);
            userManagerMock.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateUserWithDefaultRoleAsync_ShouldRollbackAndThrow_WhenAddingDefaultRoleFails()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new RegisterRequest(
                "test@test.com",
                "testuser",
                "Password123!"
            );

            userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), request.Password))
                .ReturnsAsync(IdentityResult.Success);

            roleManagerMock.Setup(x => x.RoleExistsAsync(ApplicationUserRoles.User))
                .ReturnsAsync(true);

            userManagerMock.Setup(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), ApplicationUserRoles.User))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Description = "Unable to assign default role." }
                ));

            userManagerMock.Setup(x => x.DeleteAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync(IdentityResult.Success);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.CreateUserWithDefaultRoleAsync(request);

            await act.Should().ThrowAsync<IdentityOperationException>()
                .WithMessage("Unable to assign default role.");

            userManagerMock.Verify(x => x.DeleteAsync(It.IsAny<ApplicationUser>()), Times.Once);
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldUseEmailLookup_WhenIdentifierContainsAtSign()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new LoginRequest("test@test.com", "Password123!");
            var user = CreateUser("test@test.com", "testuser");

            userManagerMock.Setup(x => x.FindByEmailAsync(request.Identifier))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, request.Password))
                .ReturnsAsync(true);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.VerifyLoginCredentialsAsync(request);

            result.Should().NotBeNull();
            result.Id.Should().Be(user.Id);
            result.Email.Should().Be(user.Email);
            result.UserName.Should().Be(user.UserName);

            userManagerMock.Verify(x => x.FindByEmailAsync(request.Identifier), Times.Once);
            userManagerMock.Verify(x => x.FindByNameAsync(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldUseUsernameLookup_WhenIdentifierDoesNotContainAtSign()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new LoginRequest("testuser", "Password123!");
            var user = CreateUser("test@test.com", "testuser");

            userManagerMock.Setup(x => x.FindByNameAsync(request.Identifier))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, request.Password))
                .ReturnsAsync(true);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.VerifyLoginCredentialsAsync(request);

            result.Should().NotBeNull();
            result.Id.Should().Be(user.Id);
            result.Email.Should().Be(user.Email);
            result.UserName.Should().Be(user.UserName);

            userManagerMock.Verify(x => x.FindByNameAsync(request.Identifier), Times.Once);
            userManagerMock.Verify(x => x.FindByEmailAsync(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldThrowUnauthorizedAccessException_WhenUserDoesNotExist()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new LoginRequest("missing@test.com", "Password123!");

            userManagerMock.Setup(x => x.FindByEmailAsync(request.Identifier))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.VerifyLoginCredentialsAsync(request);

            await act.Should().ThrowAsync<InvalidCredentialsException>()
                .WithMessage("Invalid credentials.");
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldThrowUnauthorizedAccessException_WhenPasswordIsIncorrect()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new LoginRequest("test@test.com", "WrongPassword123!");
            var user = CreateUser("test@test.com", "testuser");

            userManagerMock.Setup(x => x.FindByEmailAsync(request.Identifier))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, request.Password))
                .ReturnsAsync(false);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.VerifyLoginCredentialsAsync(request);

            await act.Should().ThrowAsync<InvalidCredentialsException>()
                .WithMessage("Invalid credentials.");
        }

        [Fact]
        public async Task VerifyLoginCredentialsAsync_ShouldThrowUnauthorizedAccessException_WhenUserIsInactive()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var request = new LoginRequest("test@test.com", "Password123!");
            var user = CreateUser("test@test.com", "testuser");
            SetIsActive(user, false);

            userManagerMock.Setup(x => x.FindByEmailAsync(request.Identifier))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, request.Password))
                .ReturnsAsync(true);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var act = async () => await service.VerifyLoginCredentialsAsync(request);

            await act.Should().ThrowAsync<InvalidCredentialsException>()
                .WithMessage("Invalid credentials.");
        }

        [Fact]
        public async Task UsernameExistAsync_ShouldReturnTrue_WhenUsernameExists()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var user = CreateUser(username: "existinguser");

            userManagerMock.Setup(x => x.FindByNameAsync("existinguser"))
                .ReturnsAsync(user);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.UsernameExistAsync("existinguser");

            result.Should().BeTrue();
            userManagerMock.Verify(x => x.FindByNameAsync("existinguser"), Times.Once);
        }

        [Fact]
        public async Task UsernameExistAsync_ShouldReturnFalse_WhenUsernameDoesNotExist()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            userManagerMock.Setup(x => x.FindByNameAsync("missinguser"))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.UsernameExistAsync("missinguser");

            result.Should().BeFalse();
            userManagerMock.Verify(x => x.FindByNameAsync("missinguser"), Times.Once);
        }

        [Fact]
        public async Task EmailExistAsync_ShouldReturnTrue_WhenEmailExists()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            var user = CreateUser(email: "existing@test.com");

            userManagerMock.Setup(x => x.FindByEmailAsync("existing@test.com"))
                .ReturnsAsync(user);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.EmailExistAsync("existing@test.com");

            result.Should().BeTrue();
            userManagerMock.Verify(x => x.FindByEmailAsync("existing@test.com"), Times.Once);
        }

        [Fact]
        public async Task EmailExistAsync_ShouldReturnFalse_WhenEmailDoesNotExist()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();

            userManagerMock.Setup(x => x.FindByEmailAsync("missing@test.com"))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());
            var result = await service.EmailExistAsync("missing@test.com");

            result.Should().BeFalse();
            userManagerMock.Verify(x => x.FindByEmailAsync("missing@test.com"), Times.Once);
        }

        [Fact]
        public async Task RegisteredUserMatchesAsync_ShouldRequireBothIdentifiersOnCreatedUser()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var createdUser = CreateUser("requested@test.com", "different-user");
            createdUser.Id = "created-user";

            userManagerMock.Setup(x => x.FindByIdAsync(createdUser.Id)).ReturnsAsync(createdUser);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var result = await service.RegisteredUserMatchesAsync(
                createdUser.Id,
                "requested@test.com",
                "requested-user");

            result.Should().BeFalse();
        }

        [Fact]
        public async Task RegisteredUserMatchesAsync_ShouldReturnTrue_WhenCreatedUserMatchesRequest()
        {
            var userManagerMock = CreateUserManagerMock();
            var roleManagerMock = CreateRoleManagerMock();
            var createdUser = CreateUser("requested@test.com", "requested-user");
            createdUser.Id = "created-user";

            userManagerMock.Setup(x => x.FindByIdAsync(createdUser.Id)).ReturnsAsync(createdUser);

            var service = new AuthService(userManagerMock.Object, roleManagerMock.Object, Mock.Of<ISecurityEventWriter>());

            var result = await service.RegisteredUserMatchesAsync(
                createdUser.Id,
                "REQUESTED@test.com",
                "REQUESTED-user");

            result.Should().BeTrue();
        }
    }
}
