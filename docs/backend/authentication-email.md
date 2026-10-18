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
- Development defaults to `Smtp` at local Mailpit (`localhost:1025`, no TLS or credentials). `Disabled` discards messages and prevents new registrations from completing.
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
- API tests normally replace SMTP, including tests using the Production environment. The dedicated Mailpit integration test exercises the real SMTP adapter against a disposable container.

- The SMTP adapter uses the built-in `System.Net.Mail` client without adding packages.
- It supports STARTTLS and username/password SMTP.
- Implicit TLS on port 465 and OAuth-only providers require a replacement adapter.
- See the [Microsoft SMTP client documentation](https://learn.microsoft.com/en-us/dotnet/api/system.net.mail.smtpclient?view=net-10.0).

- The SMTP adapter propagates failures and cancellation; workflow services decide how to handle them.
- The SMTP adapter itself does not queue or retry. Registration starts and password-recovery requests use separate workflow queues.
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
- New registration requires OTP verification before account creation. Existing unverified accounts can still log in and use this profile verification workflow.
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

## Registration before account creation

1. `POST /api/auth/register` with `{ "email": "you@example.test" }`. The response contains `registrationId`, `otpExpiresAt`, and `expiresAt`; a secure HttpOnly cookie carries that attempt's session secret. Existing accounts, delivery throttling, and failed delivery return the same public shape with unusable credentials.
2. `POST /api/auth/register/{registrationId}/verify` with `{ "otp": "123456" }` and the cookie. Successful verification returns 204 and consumes the code.
3. `POST /api/auth/register/{registrationId}/complete` with `{ "username": "you", "password": "..." }` and the cookie within five minutes. The account has confirmed email and the default User role; every pending attempt for that normalized email is deleted in the same transaction. The response is 204; sign in separately.
4. When a code expires, `POST /api/auth/register/{registrationId}/resend` with the cookie requests a replacement. The response is always HTTP 200 with a public retry window, regardless of account eligibility, cookie validity, expiry, resend limits, or SMTP outcome. The worker sends only for an eligible attempt. At most two actual resends are allowed; failed attempts remain counted.

All four operations require a trusted Origin or Referer. Clients must include credentials; session secrets and codes must never appear in URLs or logs. Public responses never return either credential. Cookies are scoped to the external path base plus `/api/auth/register` and use a separate name per attempt.

| Registration setting | Default |
| --- | --- |
| `QueueCapacity` | 100, pending start and resend requests per API instance |
| `OtpLifetimeMinutes` | 3 |
| `SessionLifetimeMinutes` | 5, starting at OTP verification |
| `MaxOtpAttempts` | 5, preserved across resends |
| `MaxOtpResends` | 2 |
| `EmailCooldownSeconds` | 30, across attempts for the same normalized email |
| `MaxEmailsPerHour` | 6, across starts and resends |
| `MaxPendingPerEmail` | 3 |
| `MaxPendingRegistrations` | 10000, across the database |

- Settings use the `Registration` section, or environment variables such as `Registration__OtpLifetimeMinutes`. Invalid limits prevent startup.
- Only OTP and session hashes are stored. OTP hashing uses the random cookie secret as an HMAC key to resist offline guessing from a database dump.
- The unverified abandonment deadline allows one code lifetime per remaining resend after the current code expires. Once the last code expires, no resend or verification succeeds. Successful verification replaces that deadline with the completion window.
- Start and resend requests enter the same bounded in-memory queue before account or pending-attempt lookup. Public responses do not wait for SMTP or reveal whether an attempt exists through response status, rejection messages, or SMTP response timing. Origin checks and request rate limits still apply.
- Resend response deadlines are eligibility-independent retry hints, not proof of a valid session or its actual server-side expiry. The UI waits until the next code deadline and suggests Start again or sign-in if no code arrives. Invalid, exhausted, or expired attempts cannot send or verify codes even when resend returns HTTP 200.
- `Registration:QueueCapacity` defaults to 100 per API instance. A full queue returns the same generic response without enqueueing another request. Queued starts and resends are lost on restart; start again if no code arrives.
- OTP deadlines are fixed when the request is accepted, including time spent in the queue. Requests whose code has expired before processing are discarded without sending an email or changing a pending record.
- Per-email PostgreSQL transaction advisory locks serialize verification, resend, and completion. A separate creation lock protects the total pending cap. Background start processing serializes through SMTP delivery; public request handling remains independent of delivery.
- Email throttle updates and cleanup use the same per-email transaction lock. Cleanup rechecks the last-send time after acquiring the lock, preserving records refreshed by an active registration.
- Verification retries recognize their saved request ID even when a concurrent verification updates the same attempt, so a lost commit acknowledgement does not count a wrong code twice. Correct codes remain consumed; replayed requests cannot verify again or extend the completion window.
- SMTP failure rolls back the pending change and resend count. Provider exception details are discarded. The caller can retry; the UI offers Start again if no usable session was created.
- SMTP acceptance and database commit are separate systems: interruption can leave an email containing an unusable code. Automatic transaction retries never send a second message after a send was attempted. Start again after an uncertain delivery failure.
- IP and global request limits are per API process. Per-email delivery limits and pending capacity are stored in PostgreSQL. Centralized global email quotas are not implemented.
- Cleanup runs every minute. Pending deletion takes the same email lock as verification and resend, then rechecks expiration so it preserves an attempt whose deadline was extended by an active request. Expired sessions are rejected even before deletion; email throttle records survive pending deletion and are retained for at least an hour or the configured cooldown, whichever is longer.

### Local Mailpit

```powershell
docker compose up -d mailpit
# API uses appsettings.Development.json for localhost:1025 SMTP.
dotnet run --project src/backend/KanbanCore.Api --launch-profile https
```

Open [Mailpit inbox](http://localhost:8025) to read registration codes. Docker Compose binds SMTP and the inbox to `127.0.0.1`; neither is publicly exposed by default. No custom domain or external service is needed. If the API runs in a container, configure SMTP Host to `mailpit` instead of `localhost`.

Change `Authentication:Email:Smtp` settings per environment to use another SMTP provider. Registration depends on `IEmailSender` and has no Mailpit-specific logic. Outside Development, SMTP requires TLS. Data protection and recovery link settings remain in effect for profile verification and password recovery.
