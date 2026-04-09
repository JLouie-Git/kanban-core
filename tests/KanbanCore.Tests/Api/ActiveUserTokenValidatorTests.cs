using FluentAssertions;
using KanbanCore.Api.Auth;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Moq;
using System.Security.Claims;

namespace KanbanCore.Tests.Api
{
    public class ActiveUserTokenValidatorTests
    {
        private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
        {
            var store = new Mock<IUserStore<ApplicationUser>>();

            return new Mock<UserManager<ApplicationUser>>(
                store.Object,
                null!,
                null!,
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                null!,
                null!,
                null!,
                null!);
        }

        [Fact]
        public async Task ValidateAsync_ShouldPass_WhenUserIsActive()
        {
            var userManager = CreateUserManagerMock();
            var user = new ApplicationUser { Id = "active-user", UserName = "active", Email = "active@test.com" };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "active-user")],
                "Bearer"));

            userManager.Setup(x => x.FindByIdAsync("active-user"))
                .ReturnsAsync(user);

            var validator = new ActiveUserTokenValidator(userManager.Object);

            var act = () => validator.ValidateAsync(principal);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task ValidateAsync_ShouldThrow_WhenUserIsInactive()
        {
            var userManager = CreateUserManagerMock();
            var user = new ApplicationUser { Id = "inactive-user", UserName = "inactive", Email = "inactive@test.com" };
            user.Deactivate();

            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "inactive-user")],
                "Bearer"));

            userManager.Setup(x => x.FindByIdAsync("inactive-user"))
                .ReturnsAsync(user);

            var validator = new ActiveUserTokenValidator(userManager.Object);

            var act = () => validator.ValidateAsync(principal);

            await act.Should().ThrowAsync<UnauthorizedAccessException>()
                .WithMessage("User account is inactive.");
        }
    }
}
