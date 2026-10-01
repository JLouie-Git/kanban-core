using System.Net;
using System.Net.Mail;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed class SmtpEmailSender(IOptions<AuthenticationEmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var smtp = options.Value.Smtp;
        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.EnableSsl,
            UseDefaultCredentials = false,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrWhiteSpace(smtp.Username))
            client.Credentials = new NetworkCredential(smtp.Username, smtp.Password);

        using var mail = new MailMessage(smtp.FromAddress, message.Recipient, message.Subject, message.Body);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(smtp.DeliveryTimeout);
        await client.SendMailAsync(mail, timeout.Token);
    }
}
