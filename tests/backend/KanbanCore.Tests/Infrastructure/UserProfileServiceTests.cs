using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Services;
using KanbanCore.Tests.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit.Sdk;

namespace KanbanCore.Tests.Infrastructure
{
    public class UserProfileServiceTests
    {
        private static DbContextOptions<AppDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"app-db-tests-{Guid.NewGuid}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock(IPasswordHasher<ApplicationUser>? passwordHasher = null)
        {
            var store = new Mock<IUserStore<ApplicationUser>>();

            return new Mock<UserManager<ApplicationUser>>(
                store.Object,
                null!,
                passwordHasher ?? new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                null!,
                null!,
                null!,
                null!
            );
        }

        private static ApplicationUser CreateUser(string email = "testc@test.com", string username = "testuser")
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
        public async Task GetByIdAsync_ReturnsProfile_WhenUserExists()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var result = await service.GetByIdAsync(user.Id, CancellationToken.None);

            result.Should().NotBeNull();
            result.Email.Should().Be(user.Email);
            result.UserName.Should().Be(user.UserName);
            result.DisplayName.Should().Be(user.DisplayName);
            result.PhoneNumber.Should().Be(user.PhoneNumber);
            result.ConcurrencyStamp.Should().Be(user.ConcurrencyStamp);
            result.CreatedAt.Should().Be(user.CreatedAt);
            result.UpdatedAt.Should().Be(user.UpdatedAt);
        }

        [Fact]
        public async Task GetByIdAsync_ThrowsException_WhenUserDoesNotExist()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            userManagerMock.Setup(x => x.FindByIdAsync("missing-user"))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new UserProfileService(userManagerMock.Object, dbContext);

            var act = async () => await service.GetByIdAsync("missing-user", CancellationToken.None);
            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsException_WhenUserDoesNotExist()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            userManagerMock.Setup(x => x.FindByIdAsync("missing-user"))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                "new@test.com",
                "newuser",
                "New User",
                "09123456789",
                "original-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, "missing-user", CancellationToken.None);
            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsException_WhenUserIsInactive()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            SetIsActive(user, false);

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                "new@test.com",
                "newuser",
                "New User",
                "09123456789",
                "original-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("*deactivated*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_UpdatesProfile_WhenRequestIsValid()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.NormalizeEmail(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpper());

            userManagerMock.Setup(x => x.NormalizeName(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpper());

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                "new@test.com",
                "newuser",
                "New Display",
                "09123456789",
                user.ConcurrencyStamp!
            );

            await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);

            user.Email.Should().Be(request.Email);
            user.NormalizedEmail.Should().Be("NEW@TEST.COM");
            user.EmailConfirmed.Should().BeFalse();

            user.UserName.Should().Be(request.UserName);
            user.NormalizedUserName.Should().Be("NEWUSER");

            user.PhoneNumber.Should().Be(request.PhoneNumber);
            user.PhoneNumberConfirmed.Should().BeFalse();

            user.DisplayName.Should().Be(request.DisplayName);
            user.ConcurrencyStamp.Should().Be("new-stamp");

            dbContext.Entry(user).Property(x => x.ConcurrencyStamp).OriginalValue.Should().Be("new-stamp");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_DoesNotResetConfirmationFlags_WhenEmailAndPhoneDoNotChange()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            user.SetDisplayName("Test Display");
            user.PhoneNumber = "09123456789";

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            var emailConfirmedBefore = user.EmailConfirmed;
            var phoneNoConfirmedBefore = user.PhoneNumberConfirmed;

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                user.Email!,
                user.UserName!,
                "Updated Display Name",
                "09987654321",
                user.ConcurrencyStamp!
            );

            await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);

            user.EmailConfirmed.Should().Be(emailConfirmedBefore);
            user.PhoneNumberConfirmed.Should().Be(phoneNoConfirmedBefore);
            user.DisplayName.Should().Be(request.DisplayName);
            user.ConcurrencyStamp.Should().Be("new-stamp");

            userManagerMock.Verify(x => x.NormalizeEmail(It.IsAny<string>()), Times.Once);
            userManagerMock.Verify(x => x.NormalizeName(It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_UpdatesUpdatedAt_WhenOnlyEmailChanges()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            user.SetDisplayName("Same Display");
            user.PhoneNumber = "09123456789";

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            var updatedAtBefore = user.UpdatedAt;

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.NormalizeEmail(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpper());

            userManagerMock.Setup(x => x.NormalizeName(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpper());

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                "updated@test.com",
                user.UserName!,
                "Same Display",
                user.PhoneNumber!,
                user.ConcurrencyStamp!
            );

            await Task.Delay(10);
            await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);

            user.UpdatedAt.Should().BeAfter(updatedAtBefore);
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsAndDoesNotSaveOrRotateStamp_WhenNoFieldsChange()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new SaveCountingAppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            user.SetDisplayName("Same Display");
            user.PhoneNumber = "09123456789";
            user.ConcurrencyStamp = "original-stamp";
            user.NormalizedEmail = user.Email!.ToUpperInvariant();
            user.NormalizedUserName = user.UserName!.ToUpperInvariant();

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();
            dbContext.SaveChangesAsyncCallCount.Should().Be(1);

            var updatedAtBefore = user.UpdatedAt;

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.NormalizeEmail(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpperInvariant());

            userManagerMock.Setup(x => x.NormalizeName(It.IsAny<string>()))
                .Returns<string>(x => x.ToUpperInvariant());

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                user.Email!,
                user.UserName!,
                user.DisplayName!,
                user.PhoneNumber!,
                user.ConcurrencyStamp!
            );

            var act = () => service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("No changes detected.");

            user.UpdatedAt.Should().Be(updatedAtBefore);
            user.ConcurrencyStamp.Should().Be("original-stamp");
            dbContext.SaveChangesAsyncCallCount.Should().Be(1);
            userManagerMock.Verify(x => x.GenerateConcurrencyStampAsync(It.IsAny<ApplicationUser>()), Times.Never);
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsConcurrencyException()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new ConcurrencyThrowingAppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            user.ConcurrencyStamp = "old-stamp";

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                user.Email!,
                user.UserName!,
                "Updated Display Name",
                "09987654321",
                "old-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another request*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsConflictException_WhenUserNameIsAlreadyTaken()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new UniqueViolationThrowingAppDbContext(options, "UserNameIndex");
            var userManagerMock = CreateUserManagerMock();

            var baseUser = new ApplicationUser { 
                Email = "base@email.com",
                UserName = "base-user"
            };

            dbContext.Users.Add(baseUser);
            dbContext.SaveChanges();

            var user = CreateUser();
            user.ConcurrencyStamp = "old-stamp";

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                user.Email!,
                baseUser.UserName!,
                "Updated Display Name",
                "09987654321",
                "old-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already taken*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsConflictException_WhenEmailIsAlreadyTaken()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new UniqueViolationThrowingAppDbContext(options, "EmailIndex");
            var userManagerMock = CreateUserManagerMock();

            var baseUser = new ApplicationUser
            {
                Email = "base@email.com",
                UserName = "base-user"
            };

            dbContext.Users.Add(baseUser);
            dbContext.SaveChanges();

            var user = CreateUser();
            user.ConcurrencyStamp = "old-stamp";

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                baseUser.Email!,
                user.UserName!,
                "Updated Display Name",
                "09987654321",
                "old-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already taken*");
        }

        [Fact]
        public async Task UpdateProfileByIdAsync_ThrowsConflictException_WhenUnknownUniqueIsViolated()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new UniqueViolationThrowingAppDbContext(options, "SomeOtherConstraint");
            var userManagerMock = CreateUserManagerMock();

            var baseUser = new ApplicationUser
            {
                Email = "base@email.com",
                UserName = "base-user"
            };

            dbContext.Users.Add(baseUser);
            dbContext.SaveChanges();

            var user = CreateUser();
            user.ConcurrencyStamp = "old-stamp";

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GenerateConcurrencyStampAsync(user))
                .ReturnsAsync("new-stamp");

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new UpdateMyProfileRequest(
                user.Email!,
                user.UserName!,
                "Updated Display Name",
                "09987654321",
                "old-stamp"
            );

            var act = async () => await service.UpdateProfileByIdAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already in use*");
        }

        [Fact]
        public async Task ChangeMyPassword_ThrowsArgumentException_WjhenUserDoesNotExist()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            userManagerMock.Setup(x => x.FindByIdAsync("missing-user"))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest (
                "OldPass123!",
                "NewPass123!"
            );

            var act = async () => await service.ChangeMyPasswordAsync(request, "missing-user", CancellationToken.None);
            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task ChangeMyPassword_ThrowsUnauthorizedException_WhenUserIsInactive()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();
            SetIsActive(user, false);

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest(
                "OldPass123!",
                "NewPass123!"
            );

            var act = async () => await service.ChangeMyPasswordAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("*deactivated*");
        }

        [Fact]
        public async Task ChangeMyPassword_ThrowsArgumentException_WhenCurrentPasswordIsIncorrect()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);
            var userManagerMock = CreateUserManagerMock();

            var user = CreateUser();

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, "WrongPass123!"))
                .ReturnsAsync(false);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest(
                "OldPass123!",
                "NewPass123!"
            );

            var act = async () => await service.ChangeMyPasswordAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*password is incorrect*");
        }

        [Fact]
        public async Task ChangeMyPassword_ThrowsArgumentException_WhenNewPasswordIsSameAsCurrentPassword()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var passwordHasher = new PasswordHasher<ApplicationUser>();
            var userManagerMock = CreateUserManagerMock(passwordHasher);

            var user = CreateUser();
            user.PasswordHash = passwordHasher.HashPassword(user, "OldPass123!");

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, "OldPass123!"))
                .ReturnsAsync(true);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest(
                "OldPass123!",
                "OldPass123!"
            );

            var act = async () => await service.ChangeMyPasswordAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("New password must be different from the current password.");
        }

        [Fact]
        public async Task ChangeMyPassword_ThrowsInvalidOperationException_WhenIdentityChangePasswordFails()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var passwordHasher = new PasswordHasher<ApplicationUser>();
            var userManagerMock = CreateUserManagerMock(passwordHasher);

            var user = CreateUser();
            user.PasswordHash = passwordHasher.HashPassword(user, "OldPass123!");

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, "OldPass123!"))
                .ReturnsAsync(true);

            userManagerMock.Setup(x => x.ChangePasswordAsync(user, "OldPass123!", "NewPass123!"))
                .ReturnsAsync(IdentityResult.Failed(
                    new IdentityError { Description = "Password must contain a special character." },
                    new IdentityError { Description = "Password must contain a number." }
                ));

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest(
                "OldPass123!",
                "NewPass123!"
            );

            var act = async () => await service.ChangeMyPasswordAsync(request, user.Id, CancellationToken.None);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Password must contain a special character., Password must contain a number.");
        }

        [Fact]
        public async Task ChangeMyPassword_CallsChangePasswordAsync_WhenRequestIsValid()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var passwordHasher = new PasswordHasher<ApplicationUser>();
            var userManagerMock = CreateUserManagerMock(passwordHasher);

            var user = CreateUser();
            user.PasswordHash = passwordHasher.HashPassword(user, "OldPass123!");

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.CheckPasswordAsync(user, "OldPass123!"))
                .ReturnsAsync(true);

            userManagerMock.Setup(x => x.ChangePasswordAsync(user, "OldPass123!", "NewPass123!"))
                .ReturnsAsync(IdentityResult.Success);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var request = new ChangeMyPasswordRequest(
                "OldPass123!",
                "NewPass123!"
            );

            await service.ChangeMyPasswordAsync(request, user.Id, CancellationToken.None);

            userManagerMock.Verify(x => x.ChangePasswordAsync(user, "OldPass123!", "NewPass123!"), Times.Once);
        }

        [Fact]
        public async Task ChangeMyPassword_RevokesAllActiveRefreshTokens_WhenRequestIsValid()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var passwordHasher = new PasswordHasher<ApplicationUser>();
            var userManagerMock = CreateUserManagerMock(passwordHasher);
            var user = CreateUser();
            user.PasswordHash = passwordHasher.HashPassword(user, "OldPass123!");
            var now = DateTime.UtcNow;

            dbContext.RefreshTokens.AddRange(
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    TokenHash = "active-token-1",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1)
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    TokenHash = "active-token-2",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1)
                },
                new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = "other-user",
                    TokenHash = "other-token",
                    CreatedAt = now.AddDays(-1),
                    ExpiresAt = now.AddDays(1)
                });
            await dbContext.SaveChangesAsync();

            userManagerMock.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            userManagerMock.Setup(x => x.CheckPasswordAsync(user, "OldPass123!")).ReturnsAsync(true);
            userManagerMock.Setup(x => x.ChangePasswordAsync(user, "OldPass123!", "NewPass123!"))
                .ReturnsAsync(IdentityResult.Success);

            var service = new UserProfileService(userManagerMock.Object, dbContext);

            await service.ChangeMyPasswordAsync(
                new ChangeMyPasswordRequest("OldPass123!", "NewPass123!"),
                user.Id,
                CancellationToken.None);

            var tokens = await dbContext.RefreshTokens
                .AsNoTracking()
                .ToDictionaryAsync(token => token.TokenHash);
            tokens["active-token-1"].RevokedAt.Should().NotBeNull();
            tokens["active-token-2"].RevokedAt.Should().NotBeNull();
            tokens["other-token"].RevokedAt.Should().BeNull();
        }

        [Fact]
        public async Task GetUserRolesAsync_ShouldThrow_WhenUserNotFound()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var userId = "user-123";
            var userManagerMock = CreateUserManagerMock();

            userManagerMock.Setup(x => x.FindByIdAsync(userId))
                .ReturnsAsync((ApplicationUser?)null);

            var service = new UserProfileService(userManagerMock.Object, dbContext);

            Func<Task> act = () => service.GetUserRolesAsync(userId);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*User not found*");

            userManagerMock.Verify(x => x.FindByIdAsync(userId), Times.Once);
            userManagerMock.Verify(x => x.GetRolesAsync(It.IsAny<ApplicationUser>()), Times.Never);
        }

        [Fact]
        public async Task GetUserRolesAsync_ShouldReturnRoles_WhenUserExists()
        {
            var options = NewInMemoryOptions();
            await using var dbContext = new AppDbContext(options);

            var userId = "user-123";
            var user = CreateUser();
            var roles = new List<string> { "Admin", "User" };
            var userManagerMock = CreateUserManagerMock();

            userManagerMock.Setup(x => x.FindByIdAsync(userId))
                .ReturnsAsync(user);

            userManagerMock.Setup(x => x.GetRolesAsync(user))
                .ReturnsAsync(roles);

            var service = new UserProfileService(userManagerMock.Object, dbContext);
            var result = await service.GetUserRolesAsync(userId);

            result.Should().BeEquivalentTo(roles);

            userManagerMock.Verify(x => x.FindByIdAsync(userId), Times.Once);
            userManagerMock.Verify(x => x.GetRolesAsync(user), Times.Once);
        }
    }
}
