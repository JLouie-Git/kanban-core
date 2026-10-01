# Kanban Core

Kanban Core is an ASP.NET Core Web API for project-based Kanban boards. It includes authentication, project membership, boards, columns, statuses, tasks, ordering, movement, and optimistic concurrency support backed by PostgreSQL.

See [authentication email delivery](authentication-email.md) for provider configuration, link URLs, local development, and test replacements.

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

The solution follows Clean Architecture. The API layer is thin, the application layer owns use cases, the domain layer owns business rules, and infrastructure owns external concerns such as EF Core, PostgreSQL, Identity, and JWT services.

```mermaid
graph LR
    C[Client] --> API[API]
    API --> APP[Application]
    APP --> DOM[Domain]
    APP --> INF[Infrastructure]
    INF --> DOM
    INF --> DB[PostgreSQL]
```

### Projects

- Backend solution: `src/backend/KanbanCore.slnx`
- `KanbanCore.Api`: controllers, authentication middleware wiring, Swagger, global exception handling, startup seeding.
- `KanbanCore.Application`: use-case handlers, DTOs, repository abstractions, validation flow, application exceptions.
- `KanbanCore.Domain`: entities, constants, domain guards, normalized naming, core state changes.
- `KanbanCore.Infrastructure`: EF Core DbContexts, entity mappings, migrations, repositories, Identity, JWT, user services.
- `KanbanCore.Tests`: unit tests for API, application, domain, and infrastructure behavior.
- `KanbanCore.IntegrationTests`: PostgreSQL-backed API and repository workflow tests using Testcontainers and Respawn.

### DbContexts

The app uses two EF Core contexts against the same PostgreSQL database:

- `AppDbContext`: ASP.NET Identity users, roles, claims, tokens.
- `KanbanDbContext`: projects, memberships, boards, columns, statuses, tasks.

Each context has its own migration history table:

- `__EFMigrationHistory_Identity`
- `__EFMigrationHistory_Kanban`

---

## Setup Instructions

### Prerequisites

- .NET 10 SDK
- Docker Desktop
- EF Core CLI tools

Install EF tools if needed:

```powershell
dotnet tool install --global dotnet-ef
```

### Start PostgreSQL With Docker

Create a repository-root `.env` file or provide the equivalent environment variables:

```dotenv
POSTGRES_DB=kanbancore
POSTGRES_USER=kanbancore
POSTGRES_PASSWORD=<strong-local-password>
```

```powershell
docker compose up -d
```

This starts PostgreSQL with:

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

The API requires a connection string and JWT settings before it can start. Use user secrets from the API project:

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
| `Cors:AllowedOrigins` | Deployment-dependent | Exact frontend origins allowed to make credentialed cross-origin requests. |
| `ForwardedHeaders:KnownProxies` | Proxy deployments | Trusted reverse-proxy IP addresses. |
| `ForwardedHeaders:KnownNetworks` | Proxy deployments | Trusted reverse-proxy networks in CIDR notation. |
| `Seeding:EnableTestUsers` | Development only | Enables development test-user seeding. |
| `Seeding:DefaultAdmin:Enabled` | Optional | Enables configurable administrator seeding. |
| `Seeding:DefaultAdmin:Username` | When enabled | Seed administrator username. |
| `Seeding:DefaultAdmin:Email` | When enabled | Seed administrator email. |
| `Seeding:DefaultAdmin:Password` | When enabled | Seed administrator password; store as a secret. |

### Apply Database Migrations

Apply Identity migrations:

```powershell
dotnet ef database update --context AppDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
```

Apply Kanban migrations:

```powershell
dotnet ef database update --context KanbanDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
```

### Production Hosts And HTTPS

- Set `ASPNETCORE_ENVIRONMENT=Production` and deployment configuration `AllowedHosts=api.example.com;kanban.example.com` using the deployment's actual hostnames. The shared default is `*` so Development, Staging, and custom environments remain usable without a host override. Production validation rejects that default and refuses to start without explicit hosts; wildcard IP addresses, URLs, and ports are also rejected. Production integration fixtures configure their own hosts.
- The application redirects HTTP to HTTPS before CORS or authentication, using public port 443 by default. Set `HttpsRedirection__HttpsPort` for a different public TLS port. This setting does not create a TLS listener: configure a certificate and HTTPS listener in Kestrel or terminate TLS at the trusted public proxy.
- The application owns HSTS by default (`max-age=2592000`, 30 days), without subdomain inclusion or preload. Do not add another HSTS header at the proxy. If the proxy already owns HSTS, set `Hsts__ManagedByProxy=true` and configure it to emit HSTS on public HTTPS responses, including errors. This setting delegates enforcement; the application cannot verify the proxy's policy.
- The public edge must accept only configured hostnames and redirect or reject HTTP before forwarding it. Restrict backend network access to the trusted proxy. Preserve the public `Host` header and overwrite `X-Forwarded-Host` and `X-Forwarded-Proto` with validated public values. Both the incoming Host and the effective forwarded host must be allowed; unknown hosts return 400.
- Configure the trusted proxy IP/network below so forwarded HTTPS avoids redirect loops. Do not enable blanket forwarded-header trust. Development and other non-Production environments retain their existing HTTPS behavior and do not emit application HSTS.
- Before rollout, verify an allowed HTTPS request succeeds with exactly one HSTS header, HTTP redirects or is rejected, unknown hosts fail, and spoofed forwarded headers from an untrusted source cannot bypass HTTPS. Ensure health probes use an allowed hostname and HTTPS (or the trusted proxy).

See Microsoft's [HTTPS and HSTS guidance](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-10.0) and [trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

### Trusted Proxy Addresses

When HTTPS terminates at a reverse proxy, configure the proxy address or network so ASP.NET Core can safely use the forwarded public scheme and host:

```json
"ForwardedHeaders": {
  "KnownProxies": ["192.0.2.10"],
  "KnownNetworks": ["198.51.100.0/24"]
}
```

The addresses above come from ranges reserved for documentation; replace them with the deployment's actual trusted proxy values. Forwarded headers are processed before CORS, HTTPS redirection, and authentication. Headers from untrusted addresses are ignored. `KnownNetworks` entries use CIDR notation, and forwarded processing is limited to one proxy hop.

- For a frontend API URL such as `https://example.test/kanban/api`, forward `/kanban/auth/*` to the API's `/auth/*` routes and `/kanban/api/*` to `/api/*`.
- When stripping `/kanban`, the trusted proxy must supply `X-Forwarded-Prefix: /kanban`. ASP.NET Core uses it to set `Request.PathBase`, which determines the refresh-cookie path.
- Configure the proxy to overwrite forwarded headers from clients. A hosting integration that already sets `Request.PathBase` also supports prefixed cookies.

---

## How To Run The API

```powershell
dotnet run --project src\backend\KanbanCore.Api
```

In development, Swagger UI is enabled. The console output will show the local HTTP/HTTPS URLs.

Common development flow:

```powershell
docker compose up -d
dotnet ef database update --context AppDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
dotnet ef database update --context KanbanDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
dotnet run --project src\backend\KanbanCore.Api
```

Run tests:

```powershell
dotnet test tests\backend\KanbanCore.Tests\KanbanCore.Tests.csproj
dotnet test tests\backend\KanbanCore.IntegrationTests\KanbanCore.IntegrationTests.csproj
```

The integration suite starts a disposable PostgreSQL container. Docker must be running.

---

## Auth Flow

Authentication uses ASP.NET Core Identity for user storage and password verification.

Successful registration, login, and refresh operations:

- Return a short-lived JWT access token.
- Issue a refresh token through an HTTP-only cookie.
- Store only the refresh token's hash on the server.

**Refresh-token lifetime**

- `Authentication:RefreshToken:LifetimeDays` controls the refresh cookie and server-side token lifetime, including rotated tokens.
- The default is `14` days. Valid values are whole days from `1` to `365`.
- Invalid values prevent the application from starting.
- Override the value through appsettings or `Authentication__RefreshToken__LifetimeDays`, then restart the API.
- The cookie path is the external path base plus `/auth`: `/auth` at the root, or `/kanban/auth` for a `/kanban` deployment. `HttpOnly`, `Secure`, and `SameSite=None` are preserved.
- Issuance and authentication cleanup use the same prefixed cookie path and also expire legacy refresh cookies at `Path=/`.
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

An attacker who knows an account identifier can deliberately trigger lockouts to temporarily block its owner. Each lockout lasts no longer than the configured maximum duration, but further failed attempts after expiration can trigger another lockout.

```mermaid
sequenceDiagram
    participant C as Client
    participant API as API
    participant ID as Identity
    participant JWT as JWT Service

    C->>API: POST auth register
    API->>ID: Create user with default role
    ID-->>API: User created
    API->>JWT: Create token
    JWT-->>API: Token and expiry
    API-->>C: Auth response

    C->>API: POST auth login
    API->>ID: Verify credentials
    ID-->>API: User and roles
    API->>JWT: Create token
    JWT-->>API: Token and expiry
    API-->>C: Auth response
```

### Endpoints

- `POST /auth/register`
- `POST /auth/login`
- `POST /auth/refresh`
- `POST /auth/logout`
- `GET /me`
- `PUT /me`
- `POST /me/change-password`

Login accepts an `Identifier`, which may be username or email depending on the service lookup.

Authenticated requests use:

```text
Authorization: Bearer <token>
```

### Security event logging

- Security events use the `KanbanCore.Security` category, stable event IDs (1000–1008), and structured `SecurityAction`, `Outcome`, `UserId`, `ActorUserId`, and `ResourceId` fields. Console output is JSON with UTC timestamps; keep this category at `Information` or lower to retain successful changes.
- Each rejected credential check is recorded at Warning, allowing repeated failures to be grouped by internal user ID. Unknown accounts have a null user ID; submitted usernames and email addresses are deliberately omitted. Newly persisted lockouts include their threshold and expiry. Attempts against an already locked account produce rejection events without extending or re-recording the lockout.
- Refresh replay detection is recorded at Warning before descendant revocation, including both the initial lookup and concurrent rotation paths. `Detected` describes the attempt, not a guarantee that cleanup completed. Its resource ID is the internal token-row ID, never the token or its hash.
- Password changes, administrator user deactivation/reactivation, administrator project reactivation/ownership transfer, and owner-initiated ownership transfer are recorded after their persistence operation succeeds. Ownership events identify the recipient, actor, and project. Already-active project reactivation and already-inactive user deactivation requests use `NoChange`; rejected administrative/password operations do not emit success events. Administrative read-only queries are not logged as changes.
- The event contract accepts identifiers and bounded metadata only. Never add request/response bodies, passwords, access/refresh tokens, token hashes, security stamps, cookies, authorization headers, or exception payloads to security events.
- These are operational logs, not a transactional or tamper-evident audit ledger: process termination or logging-provider failure can lose events, and separate repeated requests can emit repeated events. Configure durable collection, access controls, retention, and alerting in the deployment's logging system.
- Logging-provider exceptions are contained so failed-login persistence, replay revocation, and completed account changes are not interrupted. Provider exceptions are not logged through a fallback because their payloads may contain sensitive data or trigger recursive failures; monitor logging availability through the deployment's collection system.

#### Security event codes

The numeric code is the logging `EventId`, defined by `SecurityAction` in [`ISecurityEventWriter.cs`](../../src/backend/KanbanCore.Application/Common/Abstractions/ISecurityEventWriter.cs). It identifies the action; `Outcome` describes its result. These codes are independent of HTTP status codes. Filter by category `KanbanCore.Security` and event ID when investigating an action.

##### 1000 - Authentication failure

- **Action:** `AuthenticationFailed`
- **Level:** Warning
- **Meaning:** Login was rejected because the account is unknown, inactive, or locked, the password is incorrect, or the successful-login lockout reset could not be persisted.
- **When to emit:** For each rejection, not only when a threshold is reached. Record a wrong-password event before attempting to persist the failed-attempt counter.
- **Outcome:** `Rejected`.
- **Context fields:** `UserId` identifies the account when known; otherwise null. Never record the submitted login identifier.
- **Investigation use:** Group by `UserId` and time window to investigate repeated failures. Unknown-account failures cannot be grouped by submitted username or email because those values are omitted.

##### 1001 - Account lockout

- **Action:** `AccountLockedOut`
- **Level:** Warning
- **Meaning:** Failed attempts triggered a new account lockout.
- **When to emit:** Only after the lockout is persisted. Attempts against an already locked account produce `1000`, without re-recording the lockout.
- **Lost acknowledgement:** If the failed-attempt write has an uncertain result, perform a bounded read to confirm this attempt's concurrency stamp and lockout state before emitting the event. Never replay the write. If verification fails or the stamp no longer matches, do not claim a confirmed lockout. The stamp remains internal and is not logged.
- **Outcome:** `Succeeded` means the lockout was persisted, not that login succeeded.
- **Context fields:** `UserId` identifies the account; `FailedAttemptCount` is the configured lockout threshold; `LockoutEnd` is the lockout expiry.
- **Investigation use:** Identify confirmed lockouts and correlate them with preceding authentication failures.

##### 1002 - Refresh-token replay detection

- **Action:** `RefreshTokenReplayDetected`
- **Level:** Warning
- **Meaning:** A previously rotated refresh token was presented again.
- **When to emit:** Before attempting descendant revocation, including replay discovered after a concurrent rotation loses its claim. Do not use for an unknown, expired, or revoked token without replacement evidence.
- **Outcome:** `Detected` means replay was observed; it does not confirm cleanup success.
- **Context fields:** `UserId` identifies the token owner; `ResourceId` is the replayed token's internal database record ID. Never record the token or its hash.
- **Investigation use:** Investigate reuse of a rotated token and correlate attempts by user and token-record ID.

##### 1003 - Password change

- **Action:** `PasswordChanged`
- **Level:** Information
- **Meaning:** The authenticated user's password-change workflow completed, including refresh-token revocation.
- **When to emit:** After persistence. Do not emit for a rejected or failed password change.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` and `ActorUserId` both identify the user changing their password.
- **Investigation use:** Establish when the user changed their password without recording credential material.

##### 1004 - Account deactivation

- **Action:** `AccountDeactivated`
- **Level:** Information
- **Meaning:** An administrator's user-deactivation operation completed.
- **When to emit:** After the deactivation service returns successfully.
- **Outcome:** `Succeeded` when the deactivation transaction changed the account from active to inactive; `NoChange` when it found the account already inactive. The outcome comes from the persistence operation, not the handler's earlier status read.
- **Commit recovery:** If commit acknowledgement is lost, verify the operation's persisted concurrency stamp before retrying. A confirmed commit retains its original outcome, so a successful deactivation is not reclassified as `NoChange`. The stamp stays internal and is never included in security events.
- **Repeated requests:** An already-inactive request preserves the existing stamp so it cannot erase another deactivation's verification evidence. Its token and membership cleanup still runs; uncertain cleanup commits are retried using the same idempotent operations.
- **Context fields:** `UserId` identifies the affected account; `ActorUserId` identifies the administrator.
- **Investigation use:** Identify who requested account deactivation and whether the account was already inactive.

##### 1005 - Account reactivation

- **Action:** `AccountReactivated`
- **Level:** Information
- **Meaning:** An administrator reactivated an inactive user account.
- **Commit recovery:** Verify the operation-specific concurrency stamp and active state after an uncertain commit. A confirmed commit retains its original outcome; an already-active request leaves that stamp unchanged. A rolled-back attempt reloads the account before retrying.
- **When to emit:** After the reactivation service returns successfully. A target already active at the handler's initial check is rejected without an event.
- **Outcome:** `Succeeded` when this operation persisted the transition; `NoChange` when another request activated the account before the service read it. Competing saves of the same inactive account are rejected by optimistic concurrency and do not emit success events.
- **Context fields:** `UserId` identifies the affected account; `ActorUserId` identifies the administrator.
- **Investigation use:** Identify who restored access to an account.

##### 1006 - Administrator project reactivation

- **Action:** `AdminProjectReactivated`
- **Level:** Information
- **Meaning:** An administrator's project-reactivation operation completed.
- **When to emit:** After persistence, or when the project is already active. Do not use for owner-initiated reactivation.
- **Outcome:** `Succeeded` when this transaction persisted the activation; `NoChange` when the project is already active, including when a competing request activated it before a retry.
- **Commit recovery:** Match the active state and database-generated version saved by this transaction before confirming an uncertain commit. Another administrator's activation cannot confirm this request's success.
- **Context fields:** `ActorUserId` identifies the administrator; `ResourceId` identifies the project.
- **Investigation use:** Identify who requested project reactivation and whether the project was already active.

##### 1007 - Administrator ownership transfer

- **Action:** `AdminProjectOwnershipTransferred`
- **Level:** Information
- **Meaning:** Project ownership was transferred through the administrator workflow.
- **When to emit:** After the transfer is persisted. Use this code for the administrator workflow even when the administrator can also act as a project owner.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` identifies the new owner; `ActorUserId` identifies the acting administrator; `ResourceId` identifies the project.
- **Investigation use:** Identify administrative ownership changes, their recipients, and the administrators responsible.

##### 1008 - Project owner ownership transfer

- **Action:** `ProjectOwnershipTransferred`
- **Level:** Information
- **Meaning:** A project owner transferred ownership through the owner workflow.
- **When to emit:** After the transfer is persisted. Use `1007` for transfers through the administrator workflow.
- **Outcome:** `Succeeded`.
- **Context fields:** `UserId` identifies the new owner; `ActorUserId` identifies the acting owner; `ResourceId` identifies the project.
- **Investigation use:** Trace ownership changes initiated by the project owner.

#### Maintaining security events

- In code, pass the named `SecurityAction` and `SecurityOutcome` values to `ISecurityEventWriter`; do not scatter numeric literals or construct ad hoc log messages. Keep success events outside retry callbacks so a retried persistence attempt does not emit duplicate success events.
- Preserve existing numeric assignments because searches and alerts may depend on them. Add a new explicit code for a different action instead of reusing or renumbering an existing code, and update this reference and event-recording tests together.
- Ownership-transfer commit recovery verifies both the target owner and the database-generated project version returned by this transaction's update. Another transaction setting the same owner cannot confirm this actor's transfer. A later project update invalidates that evidence, so recovery conservatively retries or reports a conflict rather than assuming success. This uses the project's `xmin` concurrency column.

### Refresh-Token Security

- Refresh tokens are stored as hashes and rotated on every successful refresh.
- Each token is bound to the Identity security stamp captured when credentials are verified. Password changes therefore invalidate tokens issued from the previous credential state, including tokens created during a concurrent login race.
- Replaying an already-rotated token revokes its reachable replacement chain while replay evidence remains within the configured validity window.
- Cleanup retains recent expired ancestors needed for replay detection, but applies an absolute cutoff so long-lived sessions cannot retain an unbounded token history.
- Password changes revoke active refresh tokens and complete in the same transactional workflow as the Identity password update.

Cookie-issuing endpoints validate the request origin. Same-origin deployments behind a trusted TLS-terminating proxy use the forwarded public scheme and host for this check.

### Active User Validation

JWT validation includes an active-user check. A token for a deactivated user is rejected even if the token signature and expiry are valid.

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
- A user can join at most 5 active projects.
- Bulk add reports per-user statuses such as added, not found, inactive, already member, reactivate required, and project limit reached.

### Membership Transaction Safety

Membership additions, rejoins, ownership transfers, and project reactivation enforce the project limit through per-user membership guards.

- Guard rows are created through EF Core before serializable membership transactions begin, so concurrent first-time inserts cannot leave a transaction in PostgreSQL's aborted state.
- Ownership transfer creates guards for the supplied owner, currently persisted owner, and transfer target. Each retry also verifies the owner loaded for that attempt before locking its guard.
- Membership mutations recheck the target account's active state inside the transaction shared by `AppDbContext` and `KanbanDbContext`.
- Retry attempts reload projects whose aggregates were detached by an earlier retry or ambiguous-commit verification.
- If the database connection fails while confirming a membership transaction, the operation is treated as successful only after verifying that the requested membership was persisted and the target Identity account remains active.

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
- Columns cannot be deleted while they contain tasks.
- Deleting a column is a hard delete.

### Statuses

- Status names are unique per board, case-insensitive.
- Statuses cannot be deleted while used by tasks.
- Deleting a status is a hard delete.

### Tasks

- Task titles are unique per board, case-insensitive.
- Task order is scoped to a column.
- Task order is contiguous after create, move, reorder, and delete.
- Tasks can be moved within the same column or across columns.
- Due dates must be UTC.
- `CreatedAt` and `UpdatedAt` are stored in UTC.
- Deleting a task is a hard delete.

### Database Enforcement

The database backs important invariants with unique indexes:

- Projects: unique normalized project name per owner.
- Boards: unique normalized board name per project.
- Columns: unique normalized column name per board.
- Columns: unique order per board.
- Statuses: unique normalized status name per board.
- Tasks: unique normalized task title per board.
- Tasks: unique order per column.

---

## API Surface

All routes except registration, login, refresh, and logout require a bearer token. Resource-level authorization is applied by application handlers rather than inferred from authentication alone.

### Authentication And Profile

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/auth/register` | Create a user and authenticated session. |
| `POST` | `/auth/login` | Authenticate by username or email. |
| `POST` | `/auth/refresh` | Rotate the refresh cookie and return a new access token. |
| `POST` | `/auth/logout` | Revoke the presented refresh token and clear its cookie. |
| `GET` | `/me` | Get the current user's profile. |
| `PUT` | `/me` | Update the current user's profile. |
| `POST` | `/me/change-password` | Change password, revoke refresh sessions, and clear the current cookie. |

### Projects And Members

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/projects` | Create a project owned by the current user. |
| `GET` | `/api/projects` | Get the current user's paginated projects. |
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
| `DELETE` | `/api/boards/{boardId}/statuses/{statusId}?version={version}` | Delete a status. |
| `PATCH` | `/api/boards/{boardId}/statuses/{statusId}/active-state` | Activate or deactivate a status. |
| `GET` | `/api/boards/{boardId}/tasks?columnId={columnId}` | List tasks in a column. |
| `POST` | `/api/boards/{boardId}/tasks` | Create a task. |
| `GET` | `/api/boards/{boardId}/tasks/{taskId}` | Get task details. |
| `PUT` | `/api/boards/{boardId}/tasks/{taskId}` | Update a task. |
| `DELETE` | `/api/boards/{boardId}/tasks/{taskId}?version={version}` | Delete a task. |
| `PATCH` | `/api/boards/{boardId}/tasks/{taskId}/position` | Move or reorder a task. |
| `PATCH` | `/api/boards/{boardId}/tasks/{taskId}/active-state` | Activate or deactivate a task. |

### Administration

Administrator routes require the application admin role.

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/admin/users` | Search, filter, and paginate users. |
| `GET` | `/admin/users/lookup` | Get compact active-user selection results. |
| `GET` | `/admin/users/{userId}` | Get user details. |
| `DELETE` | `/admin/users/{userId}` | Deactivate a user and revoke active sessions. |
| `PATCH` | `/admin/users/{userId}/reactivate` | Reactivate a user. |
| `GET` | `/admin/projects` | Search, filter, and paginate projects. |
| `GET` | `/admin/projects/lookup` | Get compact active-project selection results. |
| `GET` | `/admin/projects/{projectId}` | Get project details as an administrator. |
| `GET` | `/admin/projects/{projectId}/members` | Get project members as an administrator. |
| `PATCH` | `/admin/projects/{projectId}/{userId}/ownership` | Transfer project ownership. |
| `PATCH` | `/admin/projects/{projectId}/reactivate` | Reactivate a project. |

---

## Responses, Pagination, And Errors

- These `GET` endpoints accept pagination query parameters and return the shared `PagedResponse` contract: `/api/projects`, `/api/projects/{projectId}/members`, `/api/projects/{projectId}/members/available-users`, `/api/projects/{projectId}/transfer-owner/candidates`, `/api/projects/{projectId}/boards`, `/api/projects/{projectId}/boards/project-list`, `/admin/users`, `/admin/users/lookup`, `/admin/projects`, `/admin/projects/lookup`, and `/admin/projects/{projectId}/members`.
- Column and status lists return `IReadOnlyList<...>` without pagination. The task list also returns `IReadOnlyList<...>` and is filtered by its required `columnId` query parameter.
- Successful mutations generally return `204 No Content`; create and read operations return their response DTOs.
- Model-binding failures return `400 application/problem+json` with field-keyed validation messages.
- Domain and application errors return `{ "error": "message" }` with an appropriate status.
- Common statuses are `400` for invalid input, `401` for invalid credentials or authentication, `403` for denied access, `404` for missing resources, and `409` for conflicts or stale versions.
- Unexpected exceptions return a generic `500` message and do not expose server details.

---

## Testing Strategy

- Domain tests cover entity invariants and state transitions.
- Application tests cover handler behavior, authorization, and validation orchestration.
- API tests cover routing, status codes, authentication, origin validation, and response contracts.
- Infrastructure tests cover Identity, refresh-token behavior, and repository outcomes.
- PostgreSQL integration tests cover migrations, constraints, concurrency, retryable transactions, ambiguous-commit verification, and cross-context membership workflows.

Prefer behavior-level integration coverage for workflows that depend on PostgreSQL locking, execution strategies, or both DbContexts.
