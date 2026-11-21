using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Services;

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly IOptions<AuthenticationEmailOptions> _options;

    public SmtpEmailSender(IOptions<AuthenticationEmailOptions> options)
    {
        _options = options;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var smtp = _options.Value.Smtp;
        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.EnableSsl,
            UseDefaultCredentials = false,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrWhiteSpace(smtp.Username))
            client.Credentials = new NetworkCredential(smtp.Username, smtp.Password);

        using var mail = new MailMessage(smtp.FromAddress, message.Recipient, message.Subject, message.Body);
        mail.BodyEncoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(message.HtmlBody)) {
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
                message.Body, Encoding.UTF8, MediaTypeNames.Text.Plain));
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
                message.HtmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(smtp.DeliveryTimeout);
        await client.SendMailAsync(mail, timeout.Token);
    }
}
