namespace KanbanCore.Application.Common.Abstractions;

public sealed record EmailMessage(string Recipient, string Subject, string Body, string? HtmlBody = null);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
