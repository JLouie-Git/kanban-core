using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.EmailVerification;
using Moq;

namespace KanbanCore.Tests.Application.Auth
{
    public class ConfirmEmailHandlerTests
    {
        [Theory]
        [InlineData("other-user")]
        [InlineData("USER-123")]
        public async Task HandleAsync_ShouldRejectMismatchedUserWithoutConfirmingEmail(string requestedUserId)
        {
            var currentUser = new Mock<ICurrentUser>();
            currentUser.SetupGet(user => user.UserId).Returns("user-123");
            var service = new Mock<IEmailVerificationService>(MockBehavior.Strict);
            var securityEvents = new Mock<ISecurityEventWriter>();
            var handler = new ConfirmEmailHandler(currentUser.Object, service.Object, securityEvents.Object);

            var result = await handler.HandleAsync(
                new ConfirmEmailRequest(requestedUserId, "verification-token"),
                CancellationToken.None);

            result.Should().BeFalse();
            service.VerifyNoOtherCalls();
            securityEvents.Verify(writer => writer.Write(
                It.Is<SecurityEvent>(securityEvent => securityEvent == new SecurityEvent(
                    SecurityAction.EmailVerificationConfirmed,
                    SecurityOutcome.Rejected))), Times.Once);
            securityEvents.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandleAsync_ShouldForwardMatchingUserTokenAndCancellation_AndReturnServiceResult(bool confirmed)
        {
            const string userId = "user-123";
            const string token = "verification-token";
            using var cancellation = new CancellationTokenSource();
            var currentUser = new Mock<ICurrentUser>();
            currentUser.SetupGet(user => user.UserId).Returns(userId);
            var service = new Mock<IEmailVerificationService>(MockBehavior.Strict);
            service.Setup(verification => verification.ConfirmAsync(userId, token, cancellation.Token))
                .ReturnsAsync(confirmed);
            var securityEvents = new Mock<ISecurityEventWriter>(MockBehavior.Strict);
            var handler = new ConfirmEmailHandler(currentUser.Object, service.Object, securityEvents.Object);

            var result = await handler.HandleAsync(new ConfirmEmailRequest(userId, token), cancellation.Token);

            result.Should().Be(confirmed);
            service.Verify(verification => verification.ConfirmAsync(userId, token, cancellation.Token), Times.Once);
            service.VerifyNoOtherCalls();
            securityEvents.VerifyNoOtherCalls();
        }
    }
}
