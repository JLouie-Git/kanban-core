using FluentAssertions;
using KanbanCore.Infrastructure.Identity;

namespace KanbanCore.Tests.Infrastructure.Identity
{
    public class ApplicationUserTests
    {
        private static ApplicationUser CreateValidUser()
        {
            return new ApplicationUser();
        }

        [Fact]
        public void Ctor_ShouldCreateActiveUser_WithDefaultTimestamps_AndNullDeactivatedAt()
        {
            var now = DateTime.UtcNow;

            var user = CreateValidUser();

            user.IsActive.Should().BeTrue();
            user.DisplayName.Should().BeNull();
            user.DeactivatedAt.Should().BeNull();

            user.CreatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
            user.UpdatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void SetDisplayName_ShouldThrow_WhenDisplayNameIsInvalid(string? displayName)
        {
            var user = CreateValidUser();

            var act = () => user.SetDisplayName(displayName!);

            act.Should().Throw<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public void SetDisplayName_ShouldThrow_WhenDisplayNameExceedsMaxLength()
        {
            var user = CreateValidUser();
            var tooLong = new string('A', ApplicationUser.DisplayNameMaxLength + 1);

            var act = () => user.SetDisplayName(tooLong);

            act.Should().Throw<ArgumentException>()
                .WithMessage($"*must not exceed {ApplicationUser.DisplayNameMaxLength} characters*");
        }

        [Fact]
        public void SetDisplayName_ShouldSetDisplayName_AndTouchUpdatedAt()
        {
            var user = CreateValidUser();
            var beforeUpdate = user.UpdatedAt;
            var displayName = "Test Display";

            user.SetDisplayName(displayName);

            user.DisplayName.Should().Be(displayName);
            user.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void Deactivate_ShouldSetInactive_SetDeactivatedAt_AndTouchUpdatedAt()
        {
            var user = CreateValidUser();
            var beforeUpdate = user.UpdatedAt;
            var now = DateTime.UtcNow;

            user.Deactivate();

            user.IsActive.Should().BeFalse();
            user.DeactivatedAt.Should().NotBeNull();
            user.DeactivatedAt!.Value.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
            user.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void Deactivate_ShouldBeIdempotent()
        {
            var user = CreateValidUser();

            user.Deactivate();

            var deactivatedAt = user.DeactivatedAt;
            var updatedAt = user.UpdatedAt;

            user.Deactivate();

            user.IsActive.Should().BeFalse();
            user.DeactivatedAt.Should().Be(deactivatedAt);
            user.UpdatedAt.Should().Be(updatedAt);
        }

        [Fact]
        public void Reactivate_ShouldSetActive_ClearDeactivatedAt_AndTouchUpdatedAt()
        {
            var user = CreateValidUser();
            user.Deactivate();

            var beforeUpdate = user.UpdatedAt;

            user.Reactivate();

            user.IsActive.Should().BeTrue();
            user.DeactivatedAt.Should().BeNull();
            user.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void Reactivate_ShouldBeIdempotent_WhenAlreadyActive()
        {
            var user = CreateValidUser();

            var deactivatedAt = user.DeactivatedAt;
            var updatedAt = user.UpdatedAt;

            user.Reactivate();

            user.IsActive.Should().BeTrue();
            user.DeactivatedAt.Should().Be(deactivatedAt);
            user.UpdatedAt.Should().Be(updatedAt);
        }
    }
}
