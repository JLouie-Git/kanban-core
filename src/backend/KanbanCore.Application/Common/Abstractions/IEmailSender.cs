namespace KanbanCore.Application.Common.Abstractions;

public sealed record EmailMessage(string Recipient, string Subject, string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
