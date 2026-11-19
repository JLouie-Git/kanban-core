# Kanban Core

Kanban Core is an ASP.NET Core Web API for project-based Kanban boards.

- Supports authentication, project membership, and Kanban workflows.
- Manages boards, columns, statuses, tasks, ordering, and movement.
- Records User Account, Project, Board, Column, Status, task, and comment/reply activity history with historical context.
- Uses PostgreSQL with optimistic concurrency.

See [authentication email delivery](authentication-email.md) for provider configuration, link URLs, local development, and test replacements.
See [board real-time infrastructure](realtime.md) for the authenticated SignalR hub, notifications after committed column changes, and delivery limitations.

---

## Tech Stack

- .NET 10
- ASP.NET Core Web API
- ASP.NET Core Identity
- Entity Framework Core
- PostgreSQL 16
- JWT bearer authentication
- xUnit test suite

---

## Architecture Overview

- The solution follows Clean Architecture.
- API controllers delegate workflows to the Application layer.
- Application owns use cases and abstractions; Domain owns business rules.
- Infrastructure implements persistence, Identity, JWT, and email delivery.
- The diagram shows project references. Arrows point from a project to its dependency.

```mermaid
graph LR
    API[API] --> APP[Application]
    API --> INF[Infrastructure]
    APP --> DOM[Domain]
    INF --> APP
    INF --> DOM
```

### Projects

- Backend solution: `src/backend/KanbanCore.slnx`
- `KanbanCore.Api`: controllers, authentication middleware wiring, Swagger, global exception handling, startup seeding.
- `KanbanCore.Api/HostedServices`: background workers for registration delivery and cleanup, refresh-token cleanup, password recovery, and board notifications.
- `KanbanCore.Application`: use-case handlers, DTOs, repository abstractions, validation flow, application exceptions.
- `KanbanCore.Domain`: entities, constants, domain guards, normalized naming, core state changes.
- `KanbanCore.Infrastructure`: EF Core DbContexts, entity mappings, migrations, repositories, Identity, JWT, user services.
- `KanbanCore.Tests`: unit tests for API, application, domain, and infrastructure behavior.
- `KanbanCore.IntegrationTests`: PostgreSQL-backed API and repository workflow tests using Testcontainers and Respawn.

### DbContexts

The app uses two EF Core contexts against the same PostgreSQL database:

- `AppDbContext`: ASP.NET Identity users, roles, claims, tokens.
- `KanbanDbContext`: projects, memberships, boards, columns, statuses, tasks, comments.

Each context has its own migration history table:

- `__EFMigrationHistory_Identity`
- `__EFMigrationHistory_Kanban`

---

## Setup Instructions

Run commands from the repository root. Follow these steps in order:

1. Install the prerequisites.
2. Start PostgreSQL and Mailpit with Docker.
3. Configure development secrets.
4. Apply migrations for both DbContexts.
5. Start the API using the instructions below.

### Prerequisites

- .NET 10 SDK
- Docker Desktop
- EF Core CLI tools

Install EF tools if needed:

```powershell
dotnet tool install --global dotnet-ef
```

### Start PostgreSQL And Mailpit With Docker

Create a repository-root `.env` file or provide the equivalent environment variables:

```dotenv
POSTGRES_DB=kanbancore
POSTGRES_USER=kanbancore
POSTGRES_PASSWORD=<strong-local-password>
```

```powershell
docker compose up -d
```

This starts Mailpit SMTP at `localhost:1025`, its inbox at [http://localhost:8025](http://localhost:8025), and PostgreSQL with:

- Host: `localhost`
- Port: `5432`
- Database: value from `POSTGRES_DB`
- User: value from `POSTGRES_USER`
- Password: value from `POSTGRES_PASSWORD`

Connection string:

```text
Host=localhost;Port=5432;Database=<database>;Username=<user>;Password=<password>
```

### Configure Development Secrets

- The API requires a connection string and JWT settings before it can start.
- Configure local credentials through the API project's user secrets:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=<database>;Username=<user>;Password=<password>" --project src\backend\KanbanCore.Api
dotnet user-secrets set "Jwt:Key" "<long-random-signing-key>" --project src\backend\KanbanCore.Api
dotnet user-secrets set "Jwt:Issuer" "<issuer>" --project src\backend\KanbanCore.Api
dotnet user-secrets set "Jwt:Audience" "<audience>" --project src\backend\KanbanCore.Api
```

The JWT key must be long enough for HMAC signing. Use a strong random value outside local development.

To enable default admin seeding, set the non-secret flag in `src\backend\KanbanCore.Api\appsettings.Development.json`:

```json
"Seeding": {
  "DefaultAdmin": {
    "Enabled": true
  }
}
```

Store the default admin credentials in user secrets:

```powershell
dotnet user-secrets set "Seeding:DefaultAdmin:Username" "<admin-username>" --project src\backend\KanbanCore.Api
dotnet user-secrets set "Seeding:DefaultAdmin:Email" "<admin-email>" --project src\backend\KanbanCore.Api
dotnet user-secrets set "Seeding:DefaultAdmin:Password" "<strong-admin-password>" --project src\backend\KanbanCore.Api
```

### Configuration Reference

| Key | Required | Purpose |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | Yes | PostgreSQL connection string configured for both DbContexts; each context normally creates its own database connection. |
| `Jwt:Key` | Yes | HMAC signing key; keep it outside committed configuration. |
| `Jwt:Issuer` | Yes | Expected JWT issuer. |
| `Jwt:Audience` | Yes | Expected JWT audience. |
| `Projects:MaxMembershipsPerUser` | No | Maximum active joined projects per user; defaults to `5`. Must be a positive integer; owned projects are excluded. |
| `Authentication:Email:Provider` | Built-in delivery | `Smtp`; Development defaults to local Mailpit. `Disabled` discards mail and prevents completing new registrations. |
| `Authentication:Email:VerificationUrl` | Yes | Full frontend verification URL. |
| `Authentication:Email:PasswordRecoveryUrl` | Yes | Full frontend password-recovery URL. |
| `Authentication:PasswordRecovery:QueueCapacity` | No | Maximum pending recovery requests per API instance; defaults to `100`. Pending requests are lost on restart; new requests are dropped when full. |
| `Authentication:Email:Smtp` | When using SMTP | Host, sender, transport settings, and optional secret credentials. |
| `Cors:AllowedOrigins` | Deployment-dependent | Exact frontend origins allowed to make credentialed cross-origin requests. |
| `ForwardedHeaders:KnownProxies` | Proxy deployments | Trusted reverse-proxy IP addresses. |
| `ForwardedHeaders:KnownNetworks` | Proxy deployments | Trusted reverse-proxy networks in CIDR notation. |
| `Seeding:EnableTestUsers` | Development only | Enables development test-user seeding. |
| `Seeding:DefaultAdmin:Enabled` | Optional | Enables configurable administrator seeding. |
| `Seeding:DefaultAdmin:Username` | When enabled | Seed administrator username. |
| `Seeding:DefaultAdmin:Email` | When enabled | Seed administrator email. |
| `Seeding:DefaultAdmin:Password` | When enabled | Seed administrator password; store as a secret. |

- Development settings use Mailpit without TLS or credentials and local link URLs. Mailpit ports bind only to localhost; start it with `docker compose up -d mailpit`.
- Built-in delivery outside Development requires SMTP settings before startup.
- HTTPS link URLs are required outside Development, including with a replacement sender.
- Keep SMTP credentials outside committed settings.
- See [authentication email delivery](authentication-email.md) for the complete configuration table.

### Apply Database Migrations

1. Apply Identity migrations:

   ```powershell
   dotnet ef database update --context AppDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
   ```

2. Apply Kanban migrations:

   ```powershell
   dotnet ef database update --context KanbanDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
   ```

### Production Hosts And HTTPS

#### Hosts and TLS

- Set `ASPNETCORE_ENVIRONMENT=Production`.
- Set `AllowedHosts` to the deployment's actual hostnames, separated by semicolons.
- Example: `AllowedHosts=api.example.com;kanban.example.com`.
- Production rejects the shared `*` default, wildcard IP addresses, URLs, and ports.
- Development, Staging, and custom environments allow the shared host default.
- HTTP redirects to HTTPS before CORS or authentication.
- The public HTTPS port defaults to 443; override it with `HttpsRedirection__HttpsPort`.
- Configure a certificate and HTTPS listener in Kestrel, or terminate TLS at a trusted proxy.
- The redirect-port setting does not create a TLS listener.

#### HSTS

- The application owns HSTS by default, with a 30-day lifetime (`max-age=2592000`).
- Subdomain inclusion and preload are disabled.
- Emit the header from only one owner: the application or the public proxy.
- For proxy-owned HSTS, set `Hsts__ManagedByProxy=true`.
- Configure that proxy to emit HSTS on public HTTPS responses, including errors.
- The application cannot verify the proxy's HSTS policy.
- Non-Production environments do not emit application HSTS.

#### Public proxy

- Accept only configured public hostnames.
- Redirect or reject HTTP before forwarding requests.
- Restrict backend network access to the trusted proxy.
- Preserve the public `Host` header.
- Overwrite `X-Forwarded-Host` and `X-Forwarded-Proto` with validated public values.
- Both the incoming and effective forwarded host must be allowed; unknown hosts return 400.
- Configure trusted proxy addresses below to avoid HTTPS redirect loops.
- Do not enable blanket forwarded-header trust.

#### Deployment checks

1. Confirm allowed HTTPS requests succeed with exactly one HSTS header.
2. Confirm HTTP redirects or is rejected.
3. Confirm unknown hosts fail.
4. Confirm spoofed forwarded headers from untrusted sources cannot bypass HTTPS.
5. Configure health probes with an allowed hostname and HTTPS, directly or through the trusted proxy.

See Microsoft's [HTTPS and HSTS guidance](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-10.0) and [trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

### Trusted Proxy Addresses

When HTTPS terminates at a reverse proxy, configure the proxy address or network so ASP.NET Core can safely use the forwarded public scheme and host:

```json
"ForwardedHeaders": {
  "KnownProxies": ["192.0.2.10"],
  "KnownNetworks": ["198.51.100.0/24"]
}
```

- Replace these documentation addresses with the deployment's actual trusted proxy values.
- Forwarded headers are processed before CORS, HTTPS redirection, and authentication.
- Headers from untrusted addresses are ignored.
- `KnownNetworks` entries use CIDR notation.
- Forwarded processing is limited to one proxy hop.

- For a frontend API URL such as `https://example.test/kanban/api`, forward `/kanban/api/*` to the API's `/api/*` routes.
- When stripping `/kanban`, the trusted proxy must supply `X-Forwarded-Prefix: /kanban`. ASP.NET Core uses it to set `Request.PathBase`, which determines the refresh-cookie path.
- Configure the proxy to overwrite forwarded headers from clients. A hosting integration that already sets `Request.PathBase` also supports prefixed cookies.

---

## How To Run The API

```powershell
dotnet run --project src\backend\KanbanCore.Api
```

- Development enables Swagger UI.
- Console output shows the local HTTP/HTTPS URLs.

Complete the [setup instructions](#setup-instructions) before starting the API.

Run tests:

```powershell
dotnet test tests\backend\KanbanCore.Tests\KanbanCore.Tests.csproj
dotnet test tests\backend\KanbanCore.IntegrationTests\KanbanCore.IntegrationTests.csproj
```

The integration suite starts a disposable PostgreSQL container. Docker must be running.

---

## Auth Flow

Authentication uses ASP.NET Core Identity for user storage and password verification.

Successful login and refresh operations:

- Return a short-lived JWT access token.
- Issue a refresh token through an HTTP-only cookie.
- Store only the refresh token's hash on the server.

**Refresh-token lifetime**

- `Authentication:RefreshToken:LifetimeDays` controls the refresh cookie and server-side token lifetime, including rotated tokens.
- The default is `14` days. Valid values are whole days from `1` to `365`.
- Invalid values prevent the application from starting.
- Override the value through appsettings or `Authentication__RefreshToken__LifetimeDays`, then restart the API.
- The cookie path is the external path base plus `/api/auth`.
- All application API endpoints use `/api`, including authentication, account settings, and administration.
- Examples: `/api/auth` at the root, or `/kanban/api/auth` for a `/kanban` deployment.
- Cookies retain `HttpOnly`, `Secure`, and `SameSite=None`.
- Issuance and authentication cleanup use the same prefixed cookie path.
- Existing tokens keep their stored expiration. New tokens and cookies use the configured lifetime.
- Cleanup also uses this duration as its expired-ancestor retention window. Reducing it shortens replay-history retention.

**Lockout configuration**

Account lockout protects individual accounts and works alongside endpoint rate limits. Settings belong under `Authentication:Lockout`:

- `MaxFailedAccessAttempts`: failed passwords allowed before lockout. Default: `5`.
- `InitialDuration`: duration of the first lockout. Default: `00:05:00` (5 minutes).
- `MaximumDuration`: longest duration of any single lockout. Default: `00:30:00` (30 minutes).
- Use TimeSpan format for durations, such as `01:00:00` for one hour.
- The failure threshold and initial duration must be positive.
- The maximum duration must be at least the initial duration and no greater than 365 days.
- Invalid settings prevent the application from starting.
- Environment variables use double underscores. For example, `Authentication__Lockout__MaximumDuration=01:00:00` sets the maximum to one hour.

**Lockout behavior**

- With the defaults, the fifth wrong password triggers a 5-minute lockout.
- After it expires, another five wrong passwords trigger a 10-minute lockout.
- Further lockouts increase to 20 minutes, then stay at 30 minutes until a successful login resets the escalation.
- Attempts during a lockout are rejected, even with the correct password. They do not extend the lockout.
- Expiration allows another login attempt. It does not reset the escalation level.
- A successful login clears failed attempts and escalation history. The next lockout starts at the initial duration again.
- Username and email login share the same account counter.
- Missing accounts, inactive accounts, locked accounts, and wrong passwords receive the same generic invalid-credentials response.
- Accounts with `LockoutEnabled` set to `false` are exempt from account lockout.
- Lockout does not revoke existing sessions.

**State storage and concurrent updates**

- `LockoutLevel` stores the escalation level across requests and application restarts.
- Identity's existing columns store the failed-attempt count and lockout expiry.
- Escalation and expiry are saved together. Identity checks whether another request has changed the account before saving.
- A successful password check must save the reset before a session can be issued.
- If another request changes the account at the same time, the login may be rejected. The client can retry.

- An attacker who knows an account identifier can trigger lockouts to temporarily block its owner.
- Each lockout lasts no longer than the configured maximum duration.
- Further failed attempts after expiration can trigger another lockout.

```mermaid
sequenceDiagram
    participant C as Client
    participant API as API
    participant ID as Identity
    participant JWT as JWT Service

    C->>API: Start registration with email
    API-->>C: Attempt ID and secure session cookie
    C->>API: Verify emailed OTP with session cookie
    API-->>C: Verified completion window
    C->>API: Submit username and password
    API->>ID: Create confirmed account and delete email's pending attempts
    API-->>C: Registration complete; sign in

    C->>API: POST auth login
    API->>ID: Verify credentials
    ID-->>API: User and roles
    API->>JWT: Create token
    JWT-->>API: Token and expiry
    API-->>C: Auth response
```

### Registration

- Email ownership must be verified before an Identity account is created. Start with email, verify the OTP, then submit username and password and sign in.
- Registration handlers trim email and username before validating them; passwords are preserved exactly as submitted and checked using Identity password rules.
- Start and resend requests are queued before eligibility checks; responses do not wait for SMTP.
- Queued starts and resends are lost on restart. Full queues drop new requests; codes expired before processing are not sent. Start again if no code arrives.
- Each attempt has its own secure, HttpOnly cookie and ID. Other attempts for the same email cannot verify or complete it.
- OTPs expire after three minutes; five incorrect attempts exhaust the registration. Two resends are permitted, only after code expiry, without resetting failures.
- A wrong code does not enable early resend. Start and resend return eligibility-neutral responses before background delivery checks. A resend response does not confirm a valid attempt or successful delivery; session-specific rejection reasons are not returned.
- Unverified attempts remain eligible for remaining resends until their abandonment deadline. Each issue allows one OTP lifetime per remaining resend; the final code's expiry is the final deadline.
- Verification consumes the OTP and starts a five-minute completion window. Server deadlines are enforced before cleanup runs.
- Retried verification does not count a wrong code twice, including when another request verifies the same attempt concurrently. Cleanup waits for active verification or resend and rechecks expiration before deleting the attempt.
- Account creation uses Identity password rules, confirms email, and atomically deletes all pending attempts for that normalized email. Pending attempts never reserve addresses.
- `Registration` configures OTP/completion lifetimes, attempt/resend limits, per-email cooldown/hourly delivery limits, and pending capacity. Defaults are in `appsettings.json`.
- `RateLimiting:Auth:Register` limits starts per IP; `RegistrationOperations` limits verify/resend/complete per IP; `RegistrationGlobal` limits all registration requests per API instance.
- All registration POSTs require an allowed Origin or Referer, including start. Cookies use Secure and SameSite=None for the configured frontend; use the HTTPS API profile.
- A hosted worker removes expired/exhausted attempts every minute and stale email throttle records after at least an hour (or a longer configured cooldown).
- Pending attempts and email delivery throttles are persisted in the Identity database. A unique normalized-email index protects completed accounts.
- See [registration and email delivery](authentication-email.md#registration-before-account-creation) for API payloads, SMTP configuration, and delivery limitations.

#### Registration Abuse Protection Settings

Configure these settings under `Registration` in `appsettings.json` or environment-specific configuration:

| Setting | Default | What it does | Purpose |
|---|---|---|---|
| `QueueCapacity` | `100` | Limits waiting registration starts and resends per API instance; a full queue returns the generic response without enqueueing more work. | Bounds memory use while SMTP is slow or unavailable. |
| `EmailCooldownSeconds` | `30` | Requires at least 30 seconds between registration emails to the same normalized email, across initial requests and resends. Resends also require the current OTP to expire. | Prevents rapid repeated verification emails. |
| `MaxEmailsPerHour` | `6` | Limits registration emails to six per normalized email within an hour, counting initial codes and resends together. | Limits inbox spam from repeatedly starting registrations. |
| `MaxPendingPerEmail` | `3` | Allows up to three unexpired pending registrations for the same normalized email, including verified attempts awaiting account completion. | Supports independent concurrent attempts while limiting records for one address. |
| `MaxPendingRegistrations` | `10000` | Allows up to 10,000 unexpired pending registrations across the database. Expired records awaiting cleanup do not count. | Protects database capacity against excessive registrations across many addresses. |

- Normalized email treats differently cased versions, such as `User@example.com` and `user@example.com`, as the same address.
- These limits complement per-IP/global request limits and each registration's OTP attempt/resend limits.
- Pending attempts remain independent; these limits do not reserve an email address or authorize another session.
- Rejected starts retain the same generic response shape without creating another pending registration or sending an email.

### Endpoints

- `POST /api/auth/register`
- `POST /api/auth/register/{registrationId}/verify`
- `POST /api/auth/register/{registrationId}/resend`
- `POST /api/auth/register/{registrationId}/complete`
- `POST /api/auth/login`
- `POST /api/auth/refresh`
- `POST /api/auth/logout`
- `POST /api/auth/confirm-email`
- `GET /api/me`
- `PUT /api/me`
- `POST /api/me/change-password`
- `POST /api/me/change-email`
- `POST /api/me/email-verification`

### Profile and email changes

- Supports email verification and resend from the signed-in profile; unverified users can still sign in.
- `PUT /api/me` updates `userName`, `displayName`, and `phoneNumber` with `concurrencyStamp`. Requests containing an `email` field are rejected with HTTP 400.
- Use the Change email action in the profile action rail, or `POST /api/me/change-email` with `email`, `currentPassword`, and `concurrencyStamp`.
- The current password must be correct before an email change is allowed. The address must be valid, different, and available.
- A successful change sets `EmailConfirmed` to false. Normal login remains available; use the new email or the unchanged username.
- Concurrent password/profile changes reject the email write with HTTP 409. Reload the profile before retrying.
- Email changes share the per-user password-change rate limit (`RateLimiting:Auth:ChangePassword`).

### Personal dashboard

- `GET /api/me/dashboard/statistics` uses the authenticated account.
- `totalProjects` counts active memberships across active and inactive projects. `ownedProjects` counts the subset currently owned by the account.
- `assignedTasks` counts current assignments to active tasks on active boards in active projects where the account has an active membership. It includes every status outcome.
- `completedTasks` counts eligible assigned tasks whose current status outcome is `Completed`.
- Counts are zero when there are no matching projects or tasks.
- `GET /api/me/dashboard/projects` returns up to five projects where the authenticated account has an active membership, including inactive projects. It sorts by `updatedAt` descending, then by `projectId` ascending, and returns `[]` when none qualify.
- Each preview includes only the project's ID, name, active status, and current owner. Active projects also include `activeBoardCount` and `activeMemberCount`. Inactive projects omit both count fields. Descriptions and timestamps are not included; ordering by the project's update time is applied on the server.
- Changes to boards, columns, statuses, and tasks leave the project's `updatedAt` unchanged.
- `GET /api/me/dashboard/projects/lookup` searches active projects that the authenticated account owns or has an active membership in. The optional `search` parameter matches part of the project name case-insensitively. Omit it or pass a blank value to list all eligible projects.
- Lookup items contain only `projectId` and `name`, sorted by name and then project ID. The response uses `items`, `page`, `pageSize`, `totalCount`, and `totalPages`. Pagination defaults to page 1 with 20 items and supports page sizes from 1 to 100. No matches return an empty page with zero totals.
- `GET /api/me/dashboard/projects/{projectId}/outcomes` returns current task counts for one active project where the authenticated account has an active membership. It includes all active tasks on active boards regardless of assignee.
- The response contains `unfinished` (status outcome `None`), `completed`, `cancelled`, `rejected`, and `totalTasks` (the sum of the four counts). All counts are zero when there are no eligible tasks.
- Missing and inaccessible projects return HTTP 404. An inactive project returns HTTP 409 for an active member.
- `GET /api/me/dashboard/tasks` returns up to 10 tasks currently assigned to the authenticated account. Tasks, boards, projects, and the account's project membership must all be active.
- The optional `outcome` query parameter accepts `Unfinished` (default, matching `None`), `Completed`, `Cancelled`, `Rejected`, or `All`, case-insensitively. Filters use the current task status. Invalid values return HTTP 400.
- Tasks sort by required UTC `dueDate` ascending, then by `updatedAt` descending, then by `taskId` ascending.
- Each result includes the task ID and title, the IDs and names of its project, board, and status, the current outcome, due date, and update time. The endpoint returns `[]` when none qualify.
- `GET /api/me/dashboard/tasks/completion-history` counts active tasks currently assigned to the authenticated account with a `Completed` outcome and a terminal timestamp (`FinishedAt`). Tasks must be on active boards in active projects where the account is an active member.
- The optional `range` uses the Admin Dashboard's UTC periods. `Last30Days` returns 30 days including today, `CurrentYear` (default) returns all 12 months of the current year, and `Past5Years` returns five calendar years including the current year. Invalid values return HTTP 400.
- The response includes `range` and chronological `periods` with `periodStart` and `count`. Empty periods and future months in `CurrentYear` return zero. Reassignment changes whose timeline counts the task, reopening or changing to another outcome removes it, and re-completing a task uses its new timestamp.

Login accepts an `Identifier`, which may be username or email depending on the service lookup.

Authenticated requests use:

```text
Authorization: Bearer <token>
```

### Security event logging

#### Collection and investigation

- Security events use the `KanbanCore.Security` category and stable IDs from 1000 to 1012.
- Structured fields include `SecurityAction`, `Outcome`, `UserId`, `ActorUserId`, and `ResourceId`.
- Console output is JSON with UTC timestamps.
- Keep this category at `Information` or lower to retain successful changes.
- Rejected credential checks are recorded at Warning.
- Group repeated failures by internal user ID; unknown accounts have a null user ID.
- Submitted usernames and email addresses are omitted.
- Persisted lockouts include their failure threshold and expiry.
- Attempts against locked accounts do not extend or re-record the lockout.
- Replay detection is recorded at Warning before descendant revocation.
- Password and administrative changes are recorded after successful persistence.
- Ownership events identify the recipient, actor, and project.
- Rejected operations do not emit success events.
- Administrative read-only queries are not logged as changes.

#### Limits and sensitive data

- Events contain identifiers and bounded metadata only.
- Never include request/response bodies, passwords, tokens, token hashes, or security stamps.
- Never include cookies, authorization headers, or exception payloads.
- Authentication request and response records redact their diagnostic string representations, including MVC action-argument logs at Trace level. JSON API contracts are unchanged.
- These operational logs are not a transactional or tamper-evident audit ledger.
- Process termination or logging-provider failure can lose events.
- Separate repeated requests can emit repeated events.
- Configure durable collection, access controls, retention, and alerting in the deployment's logging system.
- Logging-provider failures do not interrupt authentication or account changes.
- No fallback logs provider exceptions, which may contain sensitive data or cause recursive failures.
- Monitor logging availability through the deployment's collection system.

#### Security event codes

| Event ID | Action | Level |
| --- | --- | --- |
| 1000 | Authentication failure | Warning |
| 1001 | Account lockout | Warning |
| 1002 | Refresh-token replay detection | Warning |
| 1003 | Password change | Information |
| 1004 | Administrator account deactivation | Information |
| 1005 | Administrator account reactivation | Information |
| 1006 | Administrator project reactivation | Information |
| 1007 | Administrator ownership transfer | Information |
| 1008 | Project owner ownership transfer | Information |
| 1009 | Email verification request | Information |
| 1010 | Email verification confirmation | Information |
| 1011 | Password recovery request | Information |
| 1012 | Password reset rejection | Information |

- Event IDs identify actions; `Outcome` identifies the result.
- These IDs are independent of HTTP status codes.
- `Detected` confirms replay detection, not successful cleanup.
- `NoChange` identifies an operation that found the resource already in the requested state.
- Filter by category, event ID, user, actor, resource, and time when investigating changes.
- See the [security event reference](security-events.md) for emission rules and commit-recovery details.

### Refresh-Token Security

- Refresh tokens are stored as hashes and rotated on every successful refresh.
- Each token is bound to the Identity security stamp captured during credential verification.
- Password changes invalidate tokens issued from the previous credential state.
- This includes tokens created during a concurrent login race.
- Replaying an already-rotated token revokes its reachable replacement chain while replay evidence remains within the configured validity window.
- Cleanup retains recent expired ancestors needed for replay detection, but applies an absolute cutoff so long-lived sessions cannot retain an unbounded token history.
- Authenticated password changes revoke active refresh tokens and complete in the same transactional workflow as the Identity password update.

Cookie-issuing endpoints validate the request origin. Same-origin deployments behind a trusted TLS-terminating proxy use the forwarded public scheme and host for this check.

### Active User Validation

- JWT validation checks the account's active state and credential version using the existing account lookup.
- Access tokens carry a derived `credential_version` claim, without exposing the raw Identity security stamp.
- Password changes and resets invalidate earlier access tokens on subsequent authenticated requests, including tokens issued by delayed login or refresh requests using old credentials.
- **Known limitation:** Password changes and resets do not cancel requests already authorized before the password update. Those requests may finish; subsequent authenticated requests reject the previous tokens.
- Tokens missing the credential-version claim are rejected; signing in again obtains a current token.
- A token for a deactivated user is rejected even if its signature and expiry are valid.

### Identity Rules

- Usernames may contain letters, numbers, hyphens, periods, and underscores.
- Email addresses must be unique.
- Passwords require at least eight characters, uppercase and lowercase letters, a number, and a non-alphanumeric character.
- Registration assigns the default application role; administrator access is role-based.

### Development Seed Users

On startup, the API seeds application roles and may seed development users depending on environment configuration. Do not use seeded development credentials in production.

---

## Concurrency

The app uses optimistic concurrency with PostgreSQL `xmin`.

`xmin` is a PostgreSQL system column that changes when a row is updated. EF Core maps it as a concurrency token through each entity's `Version` property.

Entities using `xmin` include:

- `Project`
- `Board`
- `Column`
- `Status`
- `TaskItem`

Example mapping:

```csharp
b.Property(t => t.Version)
    .HasColumnName("xmin")
    .HasColumnType("xid")
    .ValueGeneratedOnAddOrUpdate()
    .IsConcurrencyToken();
```

### How Updates Work

1. A read response returns the entity `Version`.
2. The client sends that `Version` back on update, delete, reorder, move, deactivate, or reactivate commands.
3. The repository sets the original `xmin` value before saving.
4. If another request changed the row first, EF throws a concurrency exception.
5. The API returns `409 Conflict`.

This prevents lost updates without locking rows for the whole user workflow.

---

## Project And Membership Rules

Projects are owned by one user. The owner is automatically added as a project member with the `Owner` project role.

- `GET /api/projects` accepts optional `isActive=true|false`, `ownedByMe=true|false`, and `search` filters. Omitting `isActive` includes both activation states. Search matches project names, descriptions, and owners using the existing project-search conventions. Visibility, ownership, status, and search filters apply before pagination and its total count. The ownership filter requires current ownership and active membership; other visibility rules remain the same.

### Roles

- Owner: full control of the project, boards, columns, statuses, members, and tasks.
- Active member: can read project workflow data and fully manage tasks.
- Inactive member: no workflow access.
- Admin application users: can perform admin endpoints and can also participate as normal users through ownership or active project membership.

### Membership Rules

- Only the project owner can add, remove, or reactivate project members.
- The project owner cannot be added as a regular member.
- Inactive former members must be reactivated instead of re-added.
- Inactive users cannot be added to projects.
- `Projects:MaxMembershipsPerUser` limits how many active projects a user can join as a regular member (default: `5`; must be a positive integer).
- Owned projects do not count toward this limit; project creation remains unlimited.
- The same limit applies to single/bulk additions, member reactivation, project reactivation, and whether a former owner remains an active member after ownership transfer. Available-user lists exclude users who have reached the limit.
- Set the value in application configuration or through `Projects__MaxMembershipsPerUser`, then restart the API. Invalid values prevent startup. Use the same value on every API instance.
- Reducing the limit preserves existing memberships. Users at or above the new limit cannot gain another counted membership until their count drops below it.
- Bulk add reports per-user statuses such as added, not found, inactive, already member, reactivate required, and project limit reached.

### Membership Transaction Safety

Membership additions, rejoins, ownership transfers, and project reactivation enforce the project limit through per-user membership guards.

- Guard rows are created before serializable membership transactions begin.
- Concurrent first-time guard inserts cannot leave that transaction in PostgreSQL's aborted state.
- Ownership transfer guards the supplied owner, persisted owner, and transfer target.
- Each retry verifies the owner loaded for that attempt before locking its guard.
- Membership mutations recheck the target account's active state inside the transaction shared by `AppDbContext` and `KanbanDbContext`.
- Retry attempts reload projects whose aggregates were detached by an earlier retry or ambiguous-commit verification.
- A failed confirmation read does not establish that a membership transaction succeeded.
- Membership handlers verify the exact activity ID after an uncertain commit; standalone repository calls verify the requested membership and the target account's active state.

These checks prevent project-limit races, membership restoration after account deactivation, and bulk responses that report a membership which was not persisted.

### Authorization Summary

- Project and board management: owner only.
- Column and status management: owner only.
- Column/status/task read access: owner and active members.
- Task create/update/move/delete: owner and active members.
- Admin endpoints: admin role. Admin role alone does not bypass normal project or workflow authorization.

---

## Kanban Workflow Rules

### Field Constraints

| Field | Rule |
|---|---|
| Project name | Required; maximum 128 characters. |
| Project description | Required; maximum 1,024 characters. |
| Board name | Required; maximum 100 characters. |
| Board description | Optional; maximum 2,048 characters. |
| Column name | Required; maximum 25 characters. |
| Status name | Required; maximum 25 characters. |
| Task title | Required; maximum 50 characters. |
| Task description | Optional; maximum 5,000 characters. |
| Project dates | A start date is required when an end date is supplied; the end cannot precede the start; API date-times must be UTC. |
| Board dates | A start date is required when an end date is supplied, and both values must be UTC. Ordering compares calendar dates only: the end date cannot be on an earlier UTC day than the start date, while times within the same day are not ordered. A new board's start date cannot be earlier than one calendar month before the current UTC date; an update cannot newly set a start date outside that leeway. |
| Task due date | Required and expressed as UTC. A new task's due date cannot be earlier than the current UTC date; an update cannot newly select a past calendar date. |

### Columns

- Column names are unique per board, case-insensitive.
- Column order is scoped to a board.
- Column order is contiguous.
- Permanent deletion requires an inactive column with no tasks.
- Deleting a column is a hard delete.

### Statuses

- Owners reorder statuses from **Manage statuses** using Move up/Move down. The saved order also applies to status selectors and synchronizes across connected sessions.
- New statuses are appended. Inactive statuses retain their position; deleting a status preserves the relative order of the remaining statuses.
- Status positions are unique within each board and enforced by the database.
- Status names are unique per board, case-insensitive.
- Permanent deletion requires an inactive status that is not used by any task.
- Deleting a status is a hard delete.
- Owners configure `Outcome` as `None`, `Completed`, `Cancelled`, or `Rejected`; multiple statuses may share an outcome.
- `None` is nonterminal; the other three outcomes are terminal. Undefined outcomes are rejected by domain validation and a database constraint.
- Status updates that omit `Outcome` or send `null` preserve its current value.
- Changing an outcome updates all assigned tasks, including inactive tasks, atomically with the status and board state. Task concurrency versions change when their timestamps change.

### Tasks

- Task titles are unique per board, case-insensitive.
- Task order is scoped to a column.
- Task order is contiguous after create, move, reorder, and delete.
- Tasks can be moved within the same column or across columns.
- Due dates must be UTC.
- `CreatedAt` and `UpdatedAt` are stored in UTC.
- Permanent deletion requires an inactive task with no existing comments or replies and no significant activity history; blocked requests return `409` with the applicable restriction. Deactivation and reactivation preserve discussions.
- Routine task events are `TaskCreated`, `TaskActivated`, `TaskDeactivated`, `TaskRestored`, and `TaskReordered`. All other task events and all comment/reply events are significant, including deleted discussions. Removing comments does not remove their history or make the task eligible again.
- Deletion determines significance from the centralized event-type classification, independent of payloads and the legacy stored significance flag. Unknown task-linked event types block deletion; new event types require explicit classification.
- Eligibility is checked again inside each serializable deletion attempt. Concurrent task edits use the versioned task row, and PostgreSQL restricts task deletion while comments exist, including concurrent comment creation. These restrictions apply only to task permanent deletion, not parent-resource deletion.

### Task Comments

- Project owners and active project members can read and create task comments; administrator privileges grant no additional comment access.
- Only the author can edit or delete a comment, including when the requester is a project owner or administrator. Former members lose access to their comments.
- Content is trimmed, must contain non-whitespace text, and is limited to 4,000 characters. Content is plain text.
- Replies have one level: replying to a reply attaches the new comment to the original root. Cross-task parents (including cross-project parents) return `404`.
- Comment task, author, and parent are immutable. PostgreSQL enforces same-task references and rejects nested replies stored directly.
- Reads follow task access rules, including inactive tasks and boards; members cannot read inactive projects, while owners can. Writes require an active project, board, and task.
- Updates require a nonzero `Version`; deletes require a nonzero `?version={version}`. Stale versions return `409` with a modified-comment message. Deleted or unavailable comments return `404`. Each comment has its own concurrency token; comment mutations do not change the task's version.
- Deleting a comment with replies returns `409`; replies must be deleted individually by their authors first. Tasks containing comments cannot be permanently deleted.
- Responses include author user ID, nullable parent ID, UTC creation/update timestamps, PostgreSQL `xmin` version, `replyCount`, and `isEdited`.
- Top-level comments and replies are retrieved separately, oldest first by creation time then ID. Each page defaults to 20 records; `pageSize` supports 1–100. Use the returned `nextCursor` for Load More; `null` means no more records. Cursors belong to a specific task and thread and remain usable after the last returned comment is deleted. New records after the cursor can appear on later pages; pagination is not a frozen snapshot.
- Edits retain previous content, editor identity, sequential revision number, and replacement time in the same transaction. Failed or conflicting edits create no revisions. Comments remain editable when replies exist.
- Authorized project members can retrieve previous versions in revision order (oldest first). Revision records have no public write endpoints. Permanent comment deletion also deletes its revisions.
- Comment lists include `authorDisplayName` and `authorUserName`; revision history includes `editorDisplayName` and `editorUserName`. These reflect current profile values and are null if the account is unavailable. User IDs remain stable identifiers; no email addresses are included in these comment responses.
- The task drawer displays comments and replies, with revision history loaded on demand in a modal, newest replacement date first. Owners and active members can add comments to active tasks in active boards and projects through the drawer; authors can edit their own comments inline and confirm deletion in a modal. Conflicts preserve the unsaved draft and offer Reload or Cancel. Reload explicitly replaces the draft with the latest server version; Cancel retains it without saving. Saving remains blocked until a successful reload. Deleted comments cannot be recreated through stale edits. Successful comment and reply mutations publish board-scoped `TaskCommentsChanged` hints, including to the originating connection. Hints contain only project, board, task IDs and a reason; clients retrieve authoritative content through REST. Notification failures do not invalidate committed mutations.
- Pending comment work requires discard confirmation before route navigation, drawer dismissal, or voluntary sign-out; cancelling retains the draft. Browser unload requests the browser's confirmation prompt. Comment modals contain keyboard focus. Requesting another edit preserves the active editor, and hidden or refreshed threads retain inline drafts.

### Task Outcomes and Board Finalization

- Task responses expose the assigned status's `Outcome` and nullable UTC `FinishedAt`, independently of column position or task activation. API enum values are returned as strings.
- `FinishedAt` records entry into the current terminal outcome:

  | Transition | `FinishedAt` |
  |---|---|
  | `None` → `None` | Null |
  | `None` → terminal | Current UTC |
  | Terminal → `None` | Cleared |
  | Terminal → same outcome | Preserved, including moves between statuses sharing that outcome |
  | Terminal → different outcome | Current UTC |

- Status outcome changes apply the same rules to all assigned tasks. Renaming a status preserves timestamps.
- Task and status updates retain optimistic concurrency, transactional board recalculation, and recovery from lost commit acknowledgements using the written database version.
- A board is `Finished` when at least one active task exists and every active task has a terminal outcome. Inactive tasks are ignored; empty boards and boards with nonterminal active tasks use their date-based state.
- Cancelled and rejected tasks count toward board finalization but retain their distinct outcomes and are never labelled successfully completed.
- Boards persist nullable UTC `FinishedAt`: entering finalization sets it, continuous finalization preserves it (including terminal outcome changes), and reopening clears it. Finalizing again records a new time.
- Board list, details, drawer, and workspace summary responses include `FinishedAt`. Finalization takes precedence over date-based states; the original schedule is preserved.
- Task and board deactivation alone preserves timestamps. Outcome changes still update inactive tasks and can change the finished state of inactive boards.
- Status names never imply outcomes.

### User Account Activity History

- Successful registration records one `UserAccountCreated` event, including accounts whose email was verified before creation.
- Profile edits record changed display name, username, and phone number values. Email changes record `UserAccountEmailChanged` without retaining previous/new addresses or other field values. The account's email verification is reset.
- Email verification records one `UserAccountEmailVerified` transition. Password changes and successful recovery record `UserAccountPasswordChanged` with no field values; resetting to the current password produces no activity.
- Administrator deactivation/reactivation records the account transition and administrator ID in the affected account's history, including while it is inactive. Performing the action does not add an event to the administrator's own history. Existing ownership, last-admin, session revocation, and membership rules remain unchanged.
- Account events use a dedicated `AccountActivity` model with the affected user ID and no Project/Board/Task properties. Changes and history commit together in the Identity transaction using its own `AccountActivities` table; project history remains in Kanban's `Activities` table.
- Failed operations, effective no-ops, login attempts, session activity, OTP requests, and verification requests produce no account history. Passwords, hashes, OTPs, tokens, and authentication secrets are excluded.
- `GET /api/me/activities` retrieves only the authenticated account's history; the account ID comes from authentication, not request input.
- `GET /api/admin/users/{userId}/activities` requires an active system administrator, checked against current account status before target lookup. Project ownership and project roles grant no access. Administrators can retrieve deactivated accounts; nonexistent targets return `404` only after authorization.
- Both endpoints return `items`, `hasMore`, and `nextCursor`, ordered by UTC timestamp then ID descending. They share the activity filters below (`eventType`, `startAt`, `endAt`, `actorUserId`, `systemOnly`) and pagination rules (default 20, range 1–100). Account cursors are bound to the account, account scope, and filters; they cannot be reused across accounts or project history.
- Account responses include the affected user ID, event/action, timestamp, approved historical field changes, and current actor ID, display name, and nullable email. Actor names use display name → username → email → `No Display Name`. Null and missing actors use `System` and `Deleted User`. Inactive actors still resolve. Actor emails come from current profiles in both personal and administrator history. Name resolution preserves historical display-name changes. Account and project retrieval query separate tables.
- Apply both Identity and Kanban migrations before running the application.

### Project Activity History

- Creation records one `ProjectCreated` activity with the actor, UTC timestamp, and original Project name. Initial ownership and owner membership do not create separate activities.
- Meaningful edits record one `ProjectUpdated` activity containing only changed name, description, start date, and end date fields, with previous/new values. Dates use PostgreSQL microsecond precision.
- Deactivation records `ProjectDeactivated`; owner and administrator reactivation record `ProjectActivated`, each with the previous/new active state. Repeated lifecycle requests produce no additional activity. There is no separate Project restoration operation.
- Project changes and history commit atomically. Failed operations, version conflicts, and effective no-ops produce no history; retries do not duplicate activities. Historical names and field values remain independent of later edits.
- Owner and administrator ownership transfers record one `ProjectOwnershipTransferred` activity with the actor and previous/new `OwnerUserId` values. User IDs resolve to current display names through user lookup; names are not snapshotted. Automatic member additions, role changes, reactivation, or deactivation within the transfer do not create separate membership activities.
- Transfer history commits with the ownership change; failures and same-owner requests produce no activity. Existing transfer eligibility, membership limits, and authorization rules apply. Project details and active-state changes are the other supported governance changes; there is no separate governance-settings or member-role editing workflow.
- Membership changes, automatic member deactivation outside transfers, and internal date changes do not create Project activities. Direct repository saves and external SQL bypass handler recording.

### Membership Activity History

- Successful single and bulk additions record one `MembershipAdded` activity per added member; failed items, duplicates, initial project ownership, and effective no-ops do not create activities.
- Explicit removals record `MembershipRemoved`; reactivating a former member records `MembershipActivated`. Additions and removals retain the added/removed role, and reactivation retains the previous/new active state.
- Activities retain the actor ID, affected user ID, and historical Project context. User references support current account-name resolution independently of active membership; names are not copied into membership history.
- Membership changes and activities commit together. Failed transactions discard both; retries use stable activity IDs and exact commit verification.
- Ownership transfers and automatic membership changes during account/project lifecycle operations do not create these activities. Project membership roles change only through the project ownership transfer workflow. There is no separate member-role editing workflow; ownership-transfer activities are outside this membership recording scope.
- `GET /api/projects/{projectId}/activities?pageSize=20` returns project history, newest first, with stable ID ordering when timestamps tie. Page size defaults to 20 and must be between 1 and 100. Project owners and active members can read history; only owners can read inactive projects.
- Responses resolve `Actor`, `AffectedMember`, `PreviousOwner`, and `NewOwner` names from current accounts on every request, including former members and inactive accounts. Each user response includes `displayName` and a separate nullable `email` for a two-line name/email presentation. Missing or blank display names fall back to username, then email, then `No Display Name`; missing accounts display `Deleted User`, retain their recorded user ID, and return a null email. System events return an actor with a null user ID, display name `System`, and null email. Actor lookup failures fail the request rather than appearing as missing accounts. Historical snapshots and field values are unchanged.
- Responses contain `items`, `hasMore`, and `nextCursor`. Continue by sending the returned cursor (URL-encoded) with the same resource and filters; page size may change. Empty and final pages return `hasMore: false` and `nextCursor: null`. Invalid or incompatible cursors return HTTP 400. Keyset pagination uses timestamp/ID positioning, so newer inserts do not shift older pages. Existing scope/time/ID indexes support retrieval without offset scans or total-count queries. Page numbers and totals are not returned.
- `GET /api/projects/{projectId}/boards/{boardId}/activities` and `GET /api/boards/{boardId}/tasks/{taskId}/activities` use the same paginated response and ordering. Project history includes all events in that project; board history includes events in that board; task history includes events for that task, including comments and replies. Unrelated resource history is excluded.
- Retrieval follows the corresponding resource read rules, including parent-resource matching, and returns an empty page when no activity exists. It does not update stored history or expose persistence metadata.
- All three history endpoints accept optional `actorUserId`, `eventType`, `startAt`, `endAt`, and `systemOnly` query parameters. Filters combine with AND and apply on the server before pagination; omitting them returns all scoped history. Actor IDs are exact stable IDs, including IDs of deleted accounts, never display names. `systemOnly=true` selects null-actor events and cannot be combined with `actorUserId`.
- `eventType` accepts a defined `ActivityEventType` name or numeric value. Timestamps use UTC (zero offset, for example `2026-11-01T00:00:00Z`): `startAt` is inclusive and `endAt` is exclusive. Choose a date and a time in 30-minute increments: bounds must fall on `HH:00` or `HH:30`, with zero seconds and fractions. Other times return HTTP 400. Activity timestamps retain their original precision. Either bound may be omitted; when both are supplied, start must precede end. Blank actor IDs, undefined events, malformed filters, non-UTC offsets, and invalid ranges return HTTP 400. No matches return an empty page with `hasMore: false` and `nextCursor: null`. See [activity history filtering](activity-history-model.md#activity-history-retrieval) for an example.
- Account history uses the separate self-service and system administrator endpoints described above.

### Board Activity History

- Creation records one `BoardCreated` activity with the actor, UTC timestamp, original board name, and Project context.
- Meaningful edits record one `BoardUpdated` activity with previous/new values for changed name, description, start date, and end date fields. Dates use PostgreSQL microsecond precision.
- Deactivation records `BoardDeactivated`; reactivation records `BoardActivated`, including the previous/new active state. Boards have no separate restoration workflow.
- Board and Project names are event-time snapshots retained after later renames or deletion.
- Each operation and its history commit atomically. Failures, concurrency conflicts, and effective no-ops produce no history; transaction retries do not duplicate activities.
- Column/Status operations and automatic internal Board updates do not produce separate Board activities.

### Column Activity History

- Creation records one `ColumnCreated`; renaming records one `ColumnUpdated` with previous/new names.
- Deactivation, restoration, and permanent deletion record `ColumnDeactivated`, `ColumnRestored`, and `ColumnDeleted` respectively.
- A reorder action records one `ColumnReordered` for the moved column, with its previous/new position and complete before/after column order (IDs, historical names, and positions), including inactive columns.
- Requested positions beyond the last column are clamped to the final position. Unchanged effective positions produce no history.
- Internal position shifts and deletion compaction do not create separate activities.
- Each operation and its history commit atomically, with actor identity and historical Column, Board, and Project names. Failed operations and effective no-ops leave no history; retries do not duplicate activities.

### Status Activity History

- Creation records one `StatusCreated` with the initial name, outcome, and allocated position. Meaningful name/outcome edits record one `StatusUpdated` with previous/new values for changed fields.
- Deactivation, restoration, and permanent deletion record `StatusDeactivated`, `StatusRestored`, and `StatusDeleted` respectively.
- A user reorder records one `StatusReordered` for the moved status, with its previous/new position and complete before/after order (IDs, historical names, outcomes, and positions), including inactive statuses.
- Positions beyond the last status are clamped. Effective no-ops, automatically shifted positions, and internal normalization produce no Status activity.
- Operations and history commit atomically, preserving actor identity and historical Status, Board, and Project names. Failures leave no history and retries do not duplicate activities.
- Outcome changes retain the existing affected-task transition history; task and board completion recalculations do not produce additional Status activities.

### Comment Activity History

- Successful creation, meaningful edits, and supported permanent deletion record one `TaskCommentCreated`, `TaskCommentUpdated`, or `TaskCommentDeleted` event. Replies use the corresponding `TaskReply` events.
- Events retain only the affected comment/reply ID, actor user ID, UTC timestamp, and historical Task, Board, and Project context. Activity snapshots and field changes never store comment content; existing authorized comment revision history remains unchanged.
- Reply events also retain `ParentCommentId`, the root Comment ID used by the existing flattened reply workflow. This historical ID survives reply and parent deletion without retaining parent content. Activities recorded before this context was added have no parent ID.
- Activities commit with the comment mutation. Failed operations, stale requests, and edits whose normalized content is unchanged produce no activity. Existing revision/version behavior still applies to unchanged edits.
- All comment/reply events are significant and prevent task permanent deletion even after the discussion is removed. Comment deletion restrictions are unchanged; comments with replies remain protected from deletion.
- Recording occurs in comment handlers; direct repository or SQL writes bypass it. No comment activation, deactivation, or restoration workflow is exposed.

### Task Activity History

- Task creation atomically records one `TaskCreated` activity with the actor, UTC timestamp, original title, and Project/Board context; initial assignments do not create separate update activities.
- Permanent deletion removes the eligible task's activity records and records one `TaskDeleted` event in Board and Project History, retaining the actor, UTC timestamp, task ID, and title at deletion time. The event has no task-history context or live-task dependency; cleanup, deletion, column compaction, and event recording commit atomically. Existing authorization and deletion restrictions still apply.
- Task detail edits record one `TaskUpdated` activity containing changed title, description, assignee, and due-date values, with historical assignee labels. Unchanged fields are omitted.
- Column moves record `TaskMoved`; status and terminal-outcome transitions record `TaskStatusChanged`, preserving previous/new names and values.
- Combined status/detail edits produce one workflow activity. Automatic task and board `FinishedAt` changes are included in the corresponding transition rather than separate activities.
- Changing a status's configured outcome records each affected task's automatic transition, attributed to the initiating user.
- History commits atomically with the task workflow. Failed operations and effective no-ops produce no history; same-column ordering does not create movement history.

See [activity history model](activity-history-model.md) for recording rules, historical snapshots, actor identity, storage, and transaction behavior.

### Database Enforcement

The database backs important invariants with unique indexes:

- Projects: unique normalized project name per owner.
- Boards: unique normalized board name per project.
- Columns: unique normalized column name per board.
- Columns: unique order per board.
- Statuses: unique normalized status name per board.
- Statuses: unique order per board.
- Tasks: unique normalized task title per board.
- Tasks: unique order per column.

---

## API Surface

- Registration, login, refresh, logout, password recovery, and password reset do not require a bearer token.
- All other API routes require a bearer token.
- Application handlers enforce resource-level authorization in addition to authentication.

### Authentication And Profile

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/auth/register` | Queue an independent registration start and issue its session cookie; returns attempt ID and deadlines without waiting for SMTP. |
| `POST` | `/api/auth/register/{registrationId}/verify` | Verify a six-digit OTP with the matching session cookie. |
| `POST` | `/api/auth/register/{registrationId}/resend` | Replace an expired OTP within resend limits. |
| `POST` | `/api/auth/register/{registrationId}/complete` | Submit username/password during the verified window; creates a confirmed account and returns 204 without login tokens. |
| `POST` | `/api/auth/login` | Authenticate by username or email. |
| `POST` | `/api/auth/refresh` | Rotate the refresh cookie and return a new access token. |
| `POST` | `/api/auth/logout` | Revoke the presented refresh token and clear its cookie. |
| `POST` | `/api/auth/confirm-email` | Confirm a valid email token for the signed-in account. |
| `GET` | `/api/me` | Get the current user's profile. |
| `GET` | `/api/me/dashboard/statistics` | Get the current user's project and task counts. |
| `GET` | `/api/me/dashboard/projects` | Preview up to five recently updated projects with an active membership. |
| `GET` | `/api/me/dashboard/projects/lookup` | Search and page through accessible active projects by name. |
| `GET` | `/api/me/dashboard/projects/{projectId}/outcomes` | Count current task outcomes in one active project with an active membership. |
| `GET` | `/api/me/dashboard/tasks` | Preview up to 10 assigned tasks by deadline and outcome. |
| `GET` | `/api/me/dashboard/tasks/completion-history` | Get UTC completion counts for the current user's eligible assignments. |
| `PUT` | `/api/me` | Update username, display name, and phone number; email is excluded. |
| `POST` | `/api/auth/forgot-password` | Request recovery for an active account with verified email; generic response. |
| `POST` | `/api/auth/reset-password` | Reset using an Identity token; invalidate existing refresh sessions. |
| `POST` | `/api/me/change-password` | Change password, revoke refresh sessions, and clear the current cookie. |
| `POST` | `/api/me/change-email` | Change email after current-password confirmation; reset email verification. |
| `POST` | `/api/me/email-verification` | Request or resend verification for the current account's email. |

### Projects And Members

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/projects` | Create a project owned by the current user. |
| `GET` | `/api/projects` | Get the current user's paginated projects. Set `ownedByMe=true` to include only currently owned projects with an active membership, including inactive projects. |
| `GET` | `/api/projects/{projectId}` | Get accessible project details. |
| `PUT` | `/api/projects/{projectId}` | Update an owned project. |
| `DELETE` | `/api/projects/{projectId}?version={version}` | Deactivate an owned project. |
| `POST` | `/api/projects/{projectId}/reactivate?version={version}` | Reactivate an owned project. |
| `POST` | `/api/projects/{projectId}/transfer-owner` | Transfer ownership to an eligible user. |
| `GET` | `/api/projects/{projectId}/transfer-owner/candidates` | Search eligible ownership candidates. |
| `GET` | `/api/projects/{projectId}/members` | Get project members. |
| `GET` | `/api/projects/{projectId}/members/available-users` | Search active users eligible for selection. |
| `POST` | `/api/projects/{projectId}/members` | Add one member. |
| `POST` | `/api/projects/{projectId}/members/bulk` | Add multiple members with per-user results. |
| `DELETE` | `/api/projects/{projectId}/members/{userId}` | Remove a member. |
| `PATCH` | `/api/projects/{projectId}/members/{userId}/reactivate` | Reactivate a former member. |

### Boards

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/projects/{projectId}/boards` | Create a board. |
| `GET` | `/api/projects/{projectId}/boards` | Get a paginated management list. |
| `GET` | `/api/projects/{projectId}/boards/project-list` | Get the project-facing board list. |
| `GET` | `/api/projects/{projectId}/boards/{boardId}` | Get board details. |
| `GET` | `/api/projects/{projectId}/boards/{boardId}/drawer` | Get board drawer details. |
| `GET` | `/api/projects/{projectId}/boards/{boardId}/workspace-summary` | Get board, project, and access summary data. |
| `PATCH` | `/api/projects/{projectId}/boards/{boardId}` | Update a board. |
| `DELETE` | `/api/projects/{projectId}/boards/{boardId}?version={version}` | Deactivate a board. |
| `PATCH` | `/api/projects/{projectId}/boards/{boardId}/reactivate?version={version}` | Reactivate a board. |

### Columns, Statuses, And Tasks

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/boards/{boardId}/columns` | List columns. |
| `POST` | `/api/boards/{boardId}/columns` | Create a column. |
| `PUT` | `/api/boards/{boardId}/columns/{columnId}` | Update a column. |
| `DELETE` | `/api/boards/{boardId}/columns/{columnId}?version={version}` | Delete a column. |
| `PATCH` | `/api/boards/{boardId}/columns/{columnId}/order` | Reorder a column. |
| `PATCH` | `/api/boards/{boardId}/columns/{columnId}/active-state` | Activate or deactivate a column. |
| `GET` | `/api/boards/{boardId}/statuses` | List statuses. |
| `POST` | `/api/boards/{boardId}/statuses` | Create a status. |
| `PUT` | `/api/boards/{boardId}/statuses/{statusId}` | Update a status. |
| `PATCH` | `/api/boards/{boardId}/statuses/{statusId}/order` | Reorder a status using its current version. |
| `DELETE` | `/api/boards/{boardId}/statuses/{statusId}?version={version}` | Delete a status. |
| `PATCH` | `/api/boards/{boardId}/statuses/{statusId}/active-state` | Activate or deactivate a status. |
| `GET` | `/api/boards/{boardId}/tasks?columnId={columnId}` | List tasks in a column. |
| `POST` | `/api/boards/{boardId}/tasks` | Create a task. |
| `GET` | `/api/boards/{boardId}/tasks/{taskId}` | Get task details. |
| `PUT` | `/api/boards/{boardId}/tasks/{taskId}` | Update a task. |
| `DELETE` | `/api/boards/{boardId}/tasks/{taskId}?version={version}` | Delete a task. |
| `PATCH` | `/api/boards/{boardId}/tasks/{taskId}/position` | Move or reorder a task. |
| `PATCH` | `/api/boards/{boardId}/tasks/{taskId}/active-state` | Activate or deactivate a task. |

### Task Comments API

Base route: `/api/boards/{boardId}/tasks/{taskId}/comments`.

| Method | Route suffix | Request / response |
|---|---|---|
| `GET` | `?cursor={cursor}&pageSize=20` | Top-level comments as `{ "items": [...], "nextCursor": "..." }`. Omit cursor for the first page. |
| `GET` | `/{commentId}` | Latest snapshot: `id`, `content`, `version`, `updatedAt`, `isEdited`, and `replyCount`. Uses comment read access; deleted, missing, or cross-task comments return `404`. |
| `GET` | `/{commentId}/replies?cursor={cursor}&pageSize=20` | Replies to a top-level comment using the same page response. Missing or cross-task parent returns `404`; a reply used as parent returns `400`. |
| `GET` | `/{commentId}/revisions` | Previous versions in revision order, with `id`, `commentId`, `content`, `editorUserId`, `revisionNumber`, and `replacedAt`. Uses the same read access as comments; missing or cross-task comments return `404`. |
| `POST` | None | `{ "content": "Comment text", "parentCommentId": null }`; returns the created comment including its author's display name and username. |
| `PUT` | `/{commentId}` | `{ "content": "Updated text", "version": 123 }`; author only. Returns `200 OK` with saved `id`, `content`, `version`, `updatedAt`, and `isEdited`, so clients can use the new token without a follow-up read. |
| `DELETE` | `/{commentId}?version={version}` | Author only; comments with replies cannot be deleted. |

Clients read comments from `items`, URL-encode `nextCursor` when requesting another page, and load replies separately when expanding a thread.

### Administration

Administrator routes require the application admin role.

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/users` | Search, filter, and paginate users. |
| `GET` | `/api/admin/users/statistics` | Get current platform-wide `totalUsers`, `activeUsers`, and `deactivatedUsers` counts, including administrator accounts. Requires an active administrator. Responses are not cached. |
| `GET` | `/api/admin/users/registration-history` | Get UTC registration counts for all existing accounts, including administrators and deactivated accounts. Requires an active administrator and sends `Cache-Control: no-store`. |
| `GET` | `/api/admin/users/lookup` | Get compact active-user selection results. |
| `GET` | `/api/admin/users/{userId}` | Get user details. |
| `DELETE` | `/api/admin/users/{userId}` | Deactivate a user and revoke active sessions. |
| `PATCH` | `/api/admin/users/{userId}/reactivate` | Reactivate a user. |
| `GET` | `/api/admin/projects` | Search, filter, and paginate projects. |
| `GET` | `/api/admin/projects/statistics` | Get current `totalProjects`, `activeProjects`, and `inactiveProjects` counts across all owners and memberships. Requires an active administrator and sends `Cache-Control: no-store`. |
| `GET` | `/api/admin/projects/creation-history` | Get UTC creation counts for all existing projects across owners and activation states. Requires an active administrator and sends `Cache-Control: no-store`. |
| `GET` | `/api/admin/projects/lookup` | Get compact active-project selection results. |
| `GET` | `/api/admin/projects/{projectId}` | Get project details as an administrator. |
| `GET` | `/api/admin/projects/{projectId}/members` | Get project members as an administrator. |
| `PATCH` | `/api/admin/projects/{projectId}/{userId}/ownership` | Transfer project ownership. |
| `PATCH` | `/api/admin/projects/{projectId}/reactivate` | Reactivate a project. |

Registration history and project creation history accept the optional `range` query parameter.

| Range | UTC periods returned |
|---|---|
| `Last30Days` | 30 daily periods ending today |
| `CurrentYear` (default) | 12 monthly periods from January through December |
| `Past5Years` | Five yearly periods ending in the current year |

Both responses include `range`, `calculatedAtUtc`, and chronological `periods` with a `periodStart` date and a `count`. Each account or project is counted under its original creation date, including after reactivation. Empty periods and future months return zero.

Admin Dashboard server-side caching applies only to `GET /api/admin/users/registration-history` and `GET /api/admin/projects/creation-history`. Each API instance caches successful results for one hour by endpoint, selected range, and effective UTC query window. Cache hits retain the original `calculatedAtUtc`, and every request requires an active administrator. Both statistics endpoints calculate current counts on every request.

---

## Responses, Pagination, And Errors

- The following `GET` endpoints accept pagination parameters and return `PagedResponse`:

| Area | Paginated endpoints |
| --- | --- |
| Projects | `/api/projects` |
| Membership | `/api/projects/{projectId}/members`, `/api/projects/{projectId}/members/available-users` |
| Ownership candidates | `/api/projects/{projectId}/transfer-owner/candidates` |
| Boards | `/api/projects/{projectId}/boards`, `/api/projects/{projectId}/boards/project-list` |
| Administration users | `/api/admin/users`, `/api/admin/users/lookup` |
| Administration projects | `/api/admin/projects`, `/api/admin/projects/lookup`, `/api/admin/projects/{projectId}/members` |

- Column, status, and task lists return `IReadOnlyList<...>` without pagination.
- Task lists require the `columnId` query parameter.
- Successful mutations generally return `204 No Content`.
- Create and read operations return their response DTOs.
- Model-binding failures return `400 application/problem+json` with field-keyed validation messages.
- Domain and application errors return `{ "error": "message" }` with an appropriate status.
- Unexpected exceptions return a generic `500` message and do not expose server details.
- Expected business rejections derive from `ExpectedApplicationException`: invalid credentials/input, forbidden access, missing resources, and identity/business/concurrency conflicts. When handled with a non-500 response, they suppress middleware exception diagnostics (including its misleading unhandled-exception log). Security events remain enabled.
- Framework exceptions and internal application operation failures retain middleware diagnostics. New expected exception types must explicitly derive from `ExpectedApplicationException` and have an API status mapping; unmapped exceptions returning `500` remain logged.

| Status | Meaning |
| --- | --- |
| `400` | Invalid input |
| `401` | Invalid credentials or authentication |
| `403` | Denied access |
| `404` | Missing resource |
| `409` | Business conflict or stale version |
| `500` | Unexpected server error |

---

## Testing Strategy

- Domain tests cover entity invariants and state transitions.
- Application tests cover handler behavior, authorization, and validation orchestration.
- API tests cover routing, status codes, authentication, origin validation, and response contracts.
- Infrastructure tests cover Identity, refresh-token behavior, and repository outcomes.
- PostgreSQL integration tests cover migrations, constraints, concurrency, retryable transactions, ambiguous-commit verification, and cross-context membership workflows.

Prefer behavior-level integration coverage for workflows that depend on PostgreSQL locking, execution strategies, or both DbContexts.

## Troubleshooting

| Symptom | Check or action |
| --- | --- |
| API fails with missing connection string or JWT settings | Configure the keys in the configuration reference. User secrets are loaded in Development. |
| Startup rejects authentication email settings | Check link URLs and the selected provider's settings. Built-in delivery requires `Smtp` outside Development. See the [email guide](authentication-email.md). |
| PostgreSQL connection fails | Start Docker and run `docker compose up -d`. Match the API connection string to the database credentials. |
| Database tables or columns are missing | Apply migrations for both `AppDbContext` and `KanbanDbContext`. |
| Integration tests cannot start their container | Start Docker Desktop and confirm `docker info` succeeds. |
| Production rejects requests with an unknown host | Set `AllowedHosts` to the actual public hostnames and use an allowed host for probes. |
| HTTPS redirect loops behind a proxy | Configure the trusted proxy address and have it overwrite `X-Forwarded-Proto`. |
| Refresh requests fail behind a path prefix | Forward the auth routes and supply `X-Forwarded-Prefix` when stripping the public prefix. |

- Do not copy passwords, tokens, cookies, or authorization headers into troubleshooting logs.
