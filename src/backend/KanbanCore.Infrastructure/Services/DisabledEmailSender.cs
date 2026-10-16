using KanbanCore.Application.Common.Abstractions;

namespace KanbanCore.Infrastructure.Services;

// Local development can exercise callers without storing or logging recovery tokens.
public sealed class DisabledEmailSender : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
