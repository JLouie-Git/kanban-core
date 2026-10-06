# Authentication email delivery

- `IAuthenticationEmailSender` is the Application contract for verification and password-recovery messages.
- Callers supply the recipient, user ID, and raw Identity token.
- Infrastructure builds an HTML message with a verification or password-reset button using the configured endpoint URL.
- SMTP sends HTML and plain-text alternatives; the plain-text version includes the full link for clients that do not display HTML.
- Verification and password-recovery links carry URL-encoded `userId` and `token` in the URL fragment, excluded from HTTP request targets and referrers.
- The verification page replaces the link with a clean URL and retains credentials only in page memory. Reloading requires reopening the email link; older query-string verification links require requesting a new email.
- Decode these parameters once when handling the link in the frontend.
- Submit the original token to the corresponding API workflow.
- Configure link URLs to match the frontend verification and password-recovery routes.

## Environment configuration

- The API validates `Authentication:Email` on startup.
- Development defaults to `Disabled`, which discards messages.
- Recipients, bodies, and tokens are not logged.
- For local inbox inspection, select `Smtp` and configure a local SMTP capture server.
- TLS may be disabled only in Development.
- Built-in delivery requires `Smtp` outside Development.
- All delivery implementations require valid link URLs; outside Development, use HTTPS.

Set these environment variables or equivalent deployment configuration:

| Variable | Purpose |
| --- | --- |
| `Authentication__Email__Provider` | Built-in delivery: `Smtp` (or `Disabled` in Development) |
| `Authentication__Email__VerificationUrl` | Full frontend verification endpoint URL |
| `Authentication__Email__PasswordRecoveryUrl` | Full frontend recovery endpoint URL |
| `Authentication__Email__TokenLifetime` | Verification and password-reset token lifetime; default `00:05:00`, must be positive |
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
- `AddAuthenticationEmail` uses `TryAdd` to preserve existing delivery registrations.
- Register a replacement before calling it, or replace the service descriptor afterwards.
- Replacements do not require the built-in provider selector or SMTP settings.
- Link validation remains active when delivery is replaced.
- Each replacement must validate its own provider settings and enforce its transport security.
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

## Email verification

- Edit Profile updates username, display name, and phone number. Email changes use the separate Change email action in the profile action rail.
- Change email requires the current password and the profile concurrency stamp. Wrong passwords, duplicate addresses, and stale account versions cannot change the email.
- A successful email change resets verification. Request verification for the new address from Account Settings.
- Account Settings displays the email address and a Verified/Unverified badge. Below unverified addresses, a small muted hint reads "Confirm that this email address belongs to you." with an inline Verify email link for valid addresses.
- After an accepted request, the hint reads "A verification email has been sent. Check your inbox." with an inline Resend verification link. Acceptance does not guarantee inbox delivery.
- The profile displays a check icon for verified email or an exclamation icon for unverified email, with accessible labels and hover text; verified accounts have no send button. Returning to the profile window refreshes its status when no edit dialog is open.
- Authenticated `POST /api/me/email-verification` takes no body and always uses the current account's stored email. Callers cannot select another recipient.
- Eligible active, unverified accounts receive an Identity email-confirmation token through `IAuthenticationEmailSender`.
- Confirmed accounts and delivery failures retain the same HTTP 202 response; logs contain no recipient or token. Anonymous requests are rejected with HTTP 401.
- Set `Authentication:Email:VerificationUrl` to the full frontend `/verify-email` URL.
- The link page asks the user to confirm, then submits `{ "userId": "...", "token": "..." }` to `POST /api/auth/confirm-email`.
- Confirmation requires login to the account identified by the link. Signed-out users are redirected to login and then returned to the full verification URL; anonymous API calls receive HTTP 401. Links for another account receive the same HTTP 400 error as invalid tokens.
- Valid tokens set Identity `EmailConfirmed`; HTTP 204 indicates success. Invalid, expired, unknown-user, and inactive-user attempts receive the same HTTP 400 error.
- A repeated valid confirmation succeeds; an invalid token is rejected even for confirmed accounts.
- Identity data-protection tokens expire after `Authentication:Email:TokenLifetime` from generation (five minutes by default) and are bound to the user, token purpose, and security stamp.
- The email-confirmation provider also binds tokens to the normalized email address, so a link sent before an email change cannot verify the new address.
- Resending does not invalidate earlier unexpired tokens. Password/security-stamp changes invalidate existing tokens.
- `RateLimiting:Auth:EmailVerification` configures both limits (default five requests per fifteen minutes): requests are limited per signed-in user, confirmations per IP.
- Registration and normal login remain available without email verification. Registration does not send an email automatically.
- Preserve and share data-protection keys between API instances and restarts so issued links remain usable.
- `/verify-email` handles confirmation links and sends users back to their profile to request another email.

## Password recovery

- Use **Forgot your password?** on the sign-in page, or anonymous `POST /api/auth/forgot-password` with `email`.
- Active accounts with verified email receive a reset link through `IAuthenticationEmailSender`.
- Unknown, inactive, and unverified accounts and delivery failures receive the same HTTP 200 message. Acceptance does not guarantee delivery.
- Every recovery request is queued before account lookup. The HTTP response does not wait for eligibility checks, token generation, or SMTP delivery.
- A background worker uses a fresh service scope per request and sends only to accounts that are active and verified when processed.
- `Authentication:PasswordRecovery:QueueCapacity` sets the maximum queued requests (default `100`). The queue is in memory per API instance; restarts lose pending requests. A full queue drops new requests with a generic warning and preserves the same HTTP response. Users can request another link if none arrives.
- Set `Authentication:Email:PasswordRecoveryUrl` to the full frontend `/reset-password` URL.
- Recovery links carry `userId` and `token` in the URL fragment, which is excluded from HTTP request targets and referrers.
- The reset page immediately replaces the link with a clean URL and keeps credentials only in page memory. Reloading requires reopening the email link; older query-string recovery links require requesting a new email.
- Anonymous `POST /api/auth/reset-password` accepts `userId`, `token`, and `newPassword`.
- Identity enforces the existing password policy. Invalid, expired, reused, and ineligible-account links and rejected passwords return HTTP 400 with the same generic error; Identity error descriptions are not returned.
- Tokens expire after `Authentication:Email:TokenLifetime` from generation (five minutes by default) and are bound to the account, normalized email, purpose, and security stamp.
- A successful reset changes the security stamp atomically with the password, invalidating previous access tokens, refresh tokens, and reset links. Subsequent authenticated requests reject the old access tokens; requests already authorized before the reset may finish. Existing refresh-token rows remain stored but cannot authenticate.
- Reset does not sign the user in or remove an existing lockout. Sign in with the new password after any lockout expires.
- `RateLimiting:Auth:PasswordRecovery` limits requests and resets per IP, sharing a default allowance of five requests per fifteen minutes.
- Delivery failures log a generic warning without recipient or token details.
