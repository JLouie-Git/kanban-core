# Authentication email delivery

- `IAuthenticationEmailSender` is the Application contract for verification and password-recovery messages.
- Callers supply the recipient, user ID, and raw Identity token.
- Infrastructure builds a plain-text message using the configured endpoint URL.
- Links contain URL-encoded `userId` and `token` query parameters.
- The frontend decodes these parameters once.
- It submits the original token to the corresponding API workflow.
- Configure link URLs to match the frontend verification and password-recovery routes.

## Environment configuration

- The API validates `Authentication:Email` on startup.
- Development defaults to `Disabled`, which discards messages.
- Recipients, bodies, and tokens are not logged.
- For local inbox inspection, select `Smtp` and configure a local SMTP capture server.
- TLS may be disabled only in Development.
- Other environments must explicitly configure `Smtp` and HTTPS link endpoints.

Set these environment variables or equivalent deployment configuration:

| Variable | Purpose |
| --- | --- |
| `Authentication__Email__Provider` | `Smtp` (or `Disabled` in Development) |
| `Authentication__Email__VerificationUrl` | Full frontend verification endpoint URL |
| `Authentication__Email__PasswordRecoveryUrl` | Full frontend recovery endpoint URL |
| `Authentication__Email__Smtp__Host` | SMTP server hostname |
| `Authentication__Email__Smtp__Port` | SMTP port; default 587 |
| `Authentication__Email__Smtp__EnableSsl` | STARTTLS; default true, required outside Development |
| `Authentication__Email__Smtp__FromAddress` | Sender email address |
| `Authentication__Email__Smtp__Username` | Optional SMTP username |
| `Authentication__Email__Smtp__Password` | Optional SMTP password; must be paired with username |
| `Authentication__Email__Smtp__DeliveryTimeout` | Delivery deadline; default `00:00:30`, maximum five minutes |

- Keep deployed credentials in a secret store or environment variables.
- Use .NET user secrets for local credentials.
- Never place credentials in committed settings, documentation, or logs.
- Link endpoints must have no credentials, query string, or fragment.
- HTTP is allowed only for loopback URLs in Development.
- Configure full URLs to preserve any frontend deployment path prefix.

## Replacing delivery and testing

- `IEmailSender` accepts an `EmailMessage` record and cancellation token.
- `AddAuthenticationEmail` uses `TryAddScoped` to preserve existing registrations.
- Register a replacement before calling it, or replace the service descriptor afterwards.
- `IAuthenticationEmailSender` can also be mocked directly by workflow tests.
- The API integration fixture replaces email delivery.
- Tests never contact SMTP, including tests using the Production environment.

- The SMTP adapter uses the built-in `System.Net.Mail` client without adding packages.
- It supports STARTTLS and username/password SMTP.
- Implicit TLS on port 465 and OAuth-only providers require a replacement adapter.
- See the [Microsoft SMTP client documentation](https://learn.microsoft.com/en-us/dotnet/api/system.net.mail.smtpclient?view=net-10.0).

- Delivery failures and cancellation propagate to the caller.
- There is no queue or automatic retry.
- SMTP acceptance is not proof of inbox delivery.
- An interrupted send may already have been accepted.
- Account workflows must handle delivery failure after saving account state.
- Avoid logging tokens or blindly retrying uncertain sends.
