# Kanban Core

Kanban Core is an ASP.NET Core Web API for project-based Kanban boards. It includes authentication, project membership, boards, columns, statuses, tasks, ordering, movement, and optimistic concurrency support backed by PostgreSQL.

## Tech Stack

- .NET 10
- ASP.NET Core Web API
- ASP.NET Core Identity
- Entity Framework Core
- PostgreSQL 16
- JWT bearer authentication
- xUnit test suite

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
- `KanbanCore.Tests`: unit and integration-style tests for API, application, domain, and infrastructure behavior.

### DbContexts

The app uses two EF Core contexts against the same PostgreSQL database:

- `AppDbContext`: ASP.NET Identity users, roles, claims, tokens.
- `KanbanDbContext`: projects, memberships, boards, columns, statuses, tasks.

Each context has its own migration history table:

- `__EFMigrationHistory_Identity`
- `__EFMigrationHistory_Kanban`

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

### Apply Database Migrations

Apply Identity migrations:

```powershell
dotnet ef database update --context AppDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
```

Apply Kanban migrations:

```powershell
dotnet ef database update --context KanbanDbContext --project src\backend\KanbanCore.Infrastructure --startup-project src\backend\KanbanCore.Api
```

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
```

## Auth Flow

Authentication uses ASP.NET Core Identity for user storage and password verification, then issues JWT bearer tokens for API access.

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
- `GET /me`
- `PUT /me`
- `POST /me/change-password`

Login accepts an `Identifier`, which may be username or email depending on the service lookup.

Authenticated requests use:

```text
Authorization: Bearer <token>
```

### Active User Validation

JWT validation includes an active-user check. A token for a deactivated user is rejected even if the token signature and expiry are valid.

### Development Seed Users

On startup, the API seeds application roles and may seed development users depending on environment configuration. Do not use seeded development credentials in production.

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

### Authorization Summary

- Project and board management: owner only.
- Column and status management: owner only.
- Column/status/task read access: owner and active members.
- Task create/update/move/delete: owner and active members.
- Admin endpoints: admin role. Admin role alone does not bypass normal project or workflow authorization.

## Kanban Workflow Rules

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

## API Surface

Main workflow routes:

- `api/projects`
- `api/projects/{projectId}/boards`
- `api/projects/{projectId}/members`
- `api/projects/{projectId}/members/available-users` returns active user selection results with `id`, `displayName`, and `email`.
- `api/projects/{projectId}/transfer-owner/candidates` returns owner-transfer selection results with `id`, `displayName`, and `email`.
- `api/boards/{boardId}/columns`
- `api/boards/{boardId}/statuses`
- `api/boards/{boardId}/tasks`

Admin routes:

- `admin/users`
- `admin/users/lookup` returns active user selection results with `id`, `displayName`, and `email`.
- `admin/projects`
- `admin/projects/lookup` returns active project selection results with `id` and `name`.

Profile and auth routes:

- `auth`
- `me`
