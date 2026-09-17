using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace KanbanCore.Tests.Infrastructure;

public sealed class SecurityEventLoggerTests
{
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
