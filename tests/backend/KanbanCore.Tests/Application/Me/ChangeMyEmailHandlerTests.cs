using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Me.ChangeEmail;
using Moq;

namespace KanbanCore.Tests.Application.Me;

public sealed class ChangeMyEmailHandlerTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("test")]
    [InlineData("test@")]
    [InlineData("test@domain..com")]
    [InlineData("@domain.com")]
    [InlineData("test space@domain.com")]
    [InlineData("test@@domain.com")]
    [InlineData("John Doe <test@domain.com>")]
    public async Task InvalidEmail_DoesNotReachAccountMutation(string email)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(u => u.UserId).Returns("account");
        var profiles = new Mock<IUserProfileService>();
        var handler = new ChangeMyEmailHandler(currentUser.Object, profiles.Object);
        var act = () => handler.HandleAsync(new ChangeMyEmailRequest(email, "current-password", "stamp"), CancellationToken.None);
        await act.Should().ThrowAsync<ArgumentException>();
        profiles.Verify(p => p.ChangeMyEmailAsync(It.IsAny<ChangeMyEmailRequest>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
