# Security event reference

[Backend manual](README.md#security-event-logging)

## Security event codes

- The numeric code is the logging `EventId`.
- Codes are defined by `SecurityAction` in [`ISecurityEventWriter.cs`](../../src/backend/KanbanCore.Application/Common/Abstractions/ISecurityEventWriter.cs).
- The code identifies the action; `Outcome` describes its result.
- These codes are independent of HTTP status codes.
- `FailedAttemptCount` and `LockoutEnd` appear only on `AccountLockedOut` events; other events omit these fields.
- Filter by category `KanbanCore.Security` and event ID when investigating an action.

### 1000 - Authentication failure

- **Action:** `AuthenticationFailed`
- **Level:** Warning
- **Meaning:** Login was rejected because the account is unknown, inactive, or locked, the password is incorrect, or the successful-login lockout reset could not be persisted.
- **When to emit:** For each rejection, not only when a threshold is reached.
- Record a wrong-password event before attempting to persist the failed-attempt counter.
- **Outcome:** `Rejected`.
- **Context fields:** `UserId` identifies the account when known; otherwise null. Never record the submitted login identifier.
- **Investigation use:** Group by `UserId` and time window to investigate repeated failures.
- Unknown-account failures cannot be grouped by submitted username or email because those values are omitted.

### 1001 - Account lockout

- **Action:** `AccountLockedOut`
- **Level:** Warning
- **Meaning:** Failed attempts triggered a new account lockout.
- **When to emit:** Only after the lockout is persisted. Attempts against an already locked account produce `1000`, without re-recording the lockout.
- **Lost acknowledgement:** Use a bounded read to confirm this attempt's concurrency stamp and lockout state.
- Emit the event only after confirming the uncertain failed-attempt write.
- Never replay the write.
- If verification fails or the stamp no longer matches, do not claim a confirmed lockout.
- The stamp remains internal and is not logged.
- **Outcome:** `Succeeded` means the lockout was persisted, not that login succeeded.
- **Context fields:** `UserId` identifies the account; `FailedAttemptCount` is the configured lockout threshold; `LockoutEnd` is the lockout expiry.
- **Investigation use:** Identify confirmed lockouts and correlate them with preceding authentication failures.

### 1002 - Refresh-token replay detection

- **Action:** `RefreshTokenReplayDetected`
- **Level:** Warning
- **Meaning:** A previously rotated refresh token was presented again.
- **When to emit:** Before attempting descendant revocation, including replay discovered after a concurrent rotation loses its claim.
- Do not use for an unknown, expired, or revoked token without replacement evidence.
- **Outcome:** `Detected` means replay was observed; it does not confirm cleanup success.
- **Context fields:** `UserId` identifies the token owner; `ResourceId` is the replayed token's internal database record ID.
- Never record the token or its hash.
- **Investigation use:** Investigate reuse of a rotated token and correlate attempts by user and token-record ID.

### 1003 - Password change

- **Action:** `PasswordChanged`
- **Level:** Information
- **Meaning:** An authenticated password change or token-based password reset completed. Both invalidate previous access and refresh tokens through the changed security stamp; authenticated changes also revoke refresh-token rows.
- **When to emit:** After persistence. Do not emit for a rejected or failed password change.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` identifies the affected account. `ActorUserId` also identifies the user for authenticated changes; it is null for token-based resets.
- **Investigation use:** Establish when the user changed their password without recording credential material.

### 1004 - Account deactivation

- **Action:** `AccountDeactivated`
- **Level:** Information
- **Meaning:** An administrator's user-deactivation operation completed.
- **When to emit:** After the deactivation service returns successfully.
- **Outcome:** `Succeeded` when the deactivation transaction changed the account from active to inactive; `NoChange` when it found the account already inactive.
- The outcome comes from the persistence operation, not the handler's earlier status read.
- **Commit recovery:** If commit acknowledgement is lost, verify the operation's persisted concurrency stamp before retrying.
- A confirmed commit retains its original outcome, so a successful deactivation is not reclassified as `NoChange`.
- The stamp stays internal and is never included in security events.
- **Repeated requests:** An already-inactive request preserves the existing stamp so it cannot erase another deactivation's verification evidence.
- Its token and membership cleanup still runs; uncertain cleanup commits are retried using the same idempotent operations.
- **Context fields:** `UserId` identifies the affected account; `ActorUserId` identifies the administrator.
- **Investigation use:** Identify who requested account deactivation and whether the account was already inactive.

### 1005 - Account reactivation

- **Action:** `AccountReactivated`
- **Level:** Information
- **Meaning:** An administrator reactivated an inactive user account.
- **Commit recovery:** Verify the operation-specific concurrency stamp and active state after an uncertain commit.
- A confirmed commit retains its original outcome; an already-active request leaves that stamp unchanged.
- A rolled-back attempt reloads the account before retrying.
- **When to emit:** After the reactivation service returns successfully.
- A target already active at the handler's initial check is rejected without an event.
- **Outcome:** `Succeeded` when this operation persisted the transition; `NoChange` when another request activated the account before the service read it.
- Competing saves of the same inactive account are rejected by optimistic concurrency and do not emit success events.
- **Context fields:** `UserId` identifies the affected account; `ActorUserId` identifies the administrator.
- **Investigation use:** Identify who restored access to an account.

### 1006 - Administrator project reactivation

- **Action:** `AdminProjectReactivated`
- **Level:** Information
- **Meaning:** An administrator's project-reactivation operation completed.
- **When to emit:** After persistence, or when the project is already active. Do not use for owner-initiated reactivation.
- **Outcome:** `Succeeded` when this transaction persisted the activation; `NoChange` when the project is already active, including when a competing request activated it before a retry.
- **Commit recovery:** Match the active state and database-generated version saved by this transaction before confirming an uncertain commit.
- Another administrator's activation cannot confirm this request's success.
- **Context fields:** `ActorUserId` identifies the administrator; `ResourceId` identifies the project.
- **Investigation use:** Identify who requested project reactivation and whether the project was already active.

### 1007 - Administrator ownership transfer

- **Action:** `AdminProjectOwnershipTransferred`
- **Level:** Information
- **Meaning:** Project ownership was transferred through the administrator workflow.
- **When to emit:** After the transfer is persisted.
- Use this code for the administrator workflow even when the administrator can also act as a project owner.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` identifies the new owner; `ActorUserId` identifies the acting administrator; `ResourceId` identifies the project.
- **Investigation use:** Identify administrative ownership changes, their recipients, and the administrators responsible.

### 1008 - Project owner ownership transfer

- **Action:** `ProjectOwnershipTransferred`
- **Level:** Information
- **Meaning:** A project owner transferred ownership through the owner workflow.
- **When to emit:** After the transfer is persisted. Use `1007` for transfers through the administrator workflow.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` identifies the new owner; `ActorUserId` identifies the acting owner; `ResourceId` identifies the project.
- **Investigation use:** Trace ownership changes initiated by the project owner.

### 1009 - Email verification request

- **Action:** `EmailVerificationRequested`
- **Level:** Information
- **Meaning:** A request to send verification email entered the verification service.
- **When to emit:** After the initial cancellation check, before account lookup or eligibility checks.
- **Outcome:** `Succeeded` records the request, not account eligibility, token generation, or email delivery.
- **Context fields:** All optional fields are null. Never record the submitted identifier, email address, or verification token.
- **Investigation use:** Track verification-request volume without exposing which accounts need verification.
- Requests for unknown, inactive, or already-confirmed accounts produce the same event.

### 1010 - Email verification confirmation

- **Action:** `EmailVerificationConfirmed`
- **Level:** Information
- **Meaning:** An email-confirmation attempt succeeded, found the email already confirmed, or was rejected.
- **When to emit:** On a link-account mismatch, an unknown or inactive account, failed token validation, or after Identity returns a confirmation result.
- An already-confirmed account emits an event only after its token is validated.
- **Outcome:** `Succeeded` when Identity confirms the email; `NoChange` when a valid token identifies an already-confirmed email; `Rejected` for account mismatches, ineligible accounts, invalid or expired tokens, or an unsuccessful Identity result.
- **Context fields:** `UserId` identifies the account for `Succeeded` and `NoChange`; all optional fields are null for `Rejected`.
- Never record submitted identifiers, email addresses, verification tokens, or Identity error details.
- **Investigation use:** Monitor confirmation results and repeated rejections; correlate successful confirmations by internal account ID.
- Rejected attempts cannot be grouped by submitted account identifier because it is omitted.

### 1011 - Password recovery request

- **Action:** `PasswordRecoveryRequested`
- **Level:** Information
- **Meaning:** A password-recovery request completed its queue-submission attempt.
- **When to emit:** After attempting to enqueue the email, before background account lookup or delivery.
- **Outcome:** `Succeeded` records acceptance of the request, including when a full queue drops it. It does not confirm queue insertion, account eligibility, or email delivery.
- **Context fields:** All optional fields are null. Never record the submitted email, account eligibility, or reset token.
- **Investigation use:** Track recovery-request volume without revealing account existence or verification status.
- A full queue also produces a generic operational warning without the email address.

### 1012 - Password reset rejection

- **Action:** `PasswordResetRejected`
- **Level:** Information
- **Meaning:** A token-based password reset was rejected.
- **When to emit:** Before returning the generic error for an unknown, inactive, or unverified account, or when Identity returns an unsuccessful reset result.
- **Outcome:** `Rejected`, including invalid, expired, or reused tokens and passwords that fail policy validation.
- **Context fields:** All optional fields are null. Never record submitted identifiers, tokens, passwords, or Identity error details.
- **Investigation use:** Monitor rejected reset attempts without revealing account existence or the rejection reason.
- Successful resets emit `1003` (`PasswordChanged`) instead.
- Cancellation, unexpected processing exceptions, and requests rejected before reaching the service do not emit this event.

## Maintaining security events

- Pass named `SecurityAction` and `SecurityOutcome` values to `ISecurityEventWriter`.
- Do not scatter numeric literals or construct ad hoc log messages.
- Keep success events outside retry callbacks to avoid duplicate events from persistence retries.
- Preserve existing numeric assignments because searches and alerts may depend on them.
- Give each different action a new explicit code; do not reuse or renumber existing codes.
- Update this reference and event-recording tests together when changing the contract.
- Ownership-transfer recovery checks the target owner and the version saved by this transaction.
- That database-generated version comes from the project's `xmin` concurrency column.
- Another transaction setting the same owner cannot confirm this actor's transfer.
- A later project update invalidates the evidence.
- Recovery then retries or reports a conflict instead of assuming success.
