using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace KanbanCore.Tests.Infrastructure;

public sealed class SecurityEventLoggerTests
{
    public static IEnumerable<object[]> SecurityActions => Enum.GetValues<SecurityAction>()
        .Select(action => new object[] { action });

    [Theory]
    [MemberData(nameof(SecurityActions))]
    public void Write_ShouldIncludeLockoutDetailsOnlyForLockoutEvents(SecurityAction action)
    {
        var logger = new Mock<ILogger>();
        var factory = new Mock<ILoggerFactory>();
        factory.Setup(x => x.CreateLogger(SecurityEventLogger.CategoryName)).Returns(logger.Object);
        var expiry = DateTimeOffset.UtcNow.AddMinutes(5);

        new SecurityEventLogger(factory.Object).Write(new(action, SecurityOutcome.Succeeded,
            "user-id", FailedAttemptCount: 5, LockoutEnd: expiry));

        var invocation = Assert.Single(logger.Invocations);
        var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(invocation.Arguments[2])
            .ToDictionary(field => field.Key, field => field.Value);
        Assert.Equal((int)action, ((EventId)invocation.Arguments[1]).Id);
        Assert.Equal("user-id", fields["UserId"]);
        var message = invocation.Arguments[2].ToString()!;
        if (action == SecurityAction.AccountLockedOut)
        {
            Assert.Equal(5, fields["FailedAttemptCount"]);
            Assert.Equal(expiry, fields["LockoutEnd"]);
            Assert.Contains("FailedAttemptCount=5", message);
            Assert.Contains("LockoutEnd=", message);
        }
        else
        {
            Assert.False(fields.ContainsKey("FailedAttemptCount"));
            Assert.False(fields.ContainsKey("LockoutEnd"));
            Assert.DoesNotContain("FailedAttemptCount", message);
            Assert.DoesNotContain("LockoutEnd", message);
        }
    }

    [Fact]
    public void Write_ShouldNotThrow_WhenProviderCannotCreateLogger()
    {
        var factory = new Mock<ILoggerFactory>();
        factory.Setup(x => x.CreateLogger(SecurityEventLogger.CategoryName))
            .Throws(new InvalidOperationException("Provider unavailable"));

        var writer = new SecurityEventLogger(factory.Object);
        writer.Write(new(SecurityAction.AuthenticationFailed, SecurityOutcome.Rejected, "user-id"));

        factory.Verify(x => x.CreateLogger(SecurityEventLogger.CategoryName), Times.Once);
        factory.VerifyNoOtherCalls();
    }
}
