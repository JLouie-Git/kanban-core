# Kanban Core High-Level Design

## System Context

```mermaid
flowchart LR
    Browser[React Web Application]
    Api[ASP.NET Core API]
    Database[(PostgreSQL)]

    Browser -->|HTTPS and JSON| Api
    Api -->|EF Core and Npgsql| Database
```

The browser uses short-lived JWT bearer tokens for API calls and a secure, HTTP-only refresh cookie for session renewal. The API is the sole authority for authentication, authorization, business rules, and persisted state.

## Clean Architecture

```mermaid
flowchart LR
    Api[KanbanCore.Api]
    Application[KanbanCore.Application]
    Domain[KanbanCore.Domain]
    Infrastructure[KanbanCore.Infrastructure]
    PostgreSQL[(PostgreSQL)]

    Api --> Application
    Api --> Infrastructure
    Application --> Domain
    Infrastructure --> Application
    Infrastructure --> Domain
    Infrastructure --> PostgreSQL
```

- `KanbanCore.Api` owns HTTP routing, middleware, authentication wiring, response mapping, and dependency composition.
- `KanbanCore.Application` owns use-case handlers, DTOs, exceptions, pagination, and persistence/service abstractions.
- `KanbanCore.Domain` owns entities, value rules, state transitions, normalization, and invariants without infrastructure dependencies.
- `KanbanCore.Infrastructure` implements application abstractions with EF Core, PostgreSQL, ASP.NET Core Identity, JWTs, repositories, and cross-context transactions.

## Core Data Model

```mermaid
erDiagram
    IDENTITY_USER ||--o{ REFRESH_TOKEN : owns
    IDENTITY_USER ||--o{ PROJECT : owns
    IDENTITY_USER ||--o{ PROJECT_MEMBER : joins
    IDENTITY_USER ||--o| MEMBERSHIP_LIMIT_GUARD : serializes
    IDENTITY_USER o|--o{ TASK_ITEM : may_be_assigned

    PROJECT ||--|{ PROJECT_MEMBER : contains
    PROJECT ||--o{ BOARD : contains
    BOARD ||--o{ COLUMN : contains
    BOARD ||--o{ STATUS : defines
    BOARD ||--o{ TASK_ITEM : contains
    COLUMN ||--o{ TASK_ITEM : positions
    STATUS ||--o{ TASK_ITEM : classifies

    IDENTITY_USER {
        string Id PK
        string UserName
        string Email
        bool IsActive
        string SecurityStamp
    }

    REFRESH_TOKEN {
        uuid Id PK
        string UserId FK
        string TokenHash UK
        string SecurityStamp "nullable"
        datetime ExpiresAt
        datetime RevokedAt "nullable"
        string ReplacedByTokenHash "nullable"
    }

    PROJECT {
        uuid Id PK
        string OwnerUserId
        string Name
        string NormalizedName
        bool IsActive
        uint Version
    }

    PROJECT_MEMBER {
        uuid ProjectId PK,FK
        string UserId PK
        string ProjectRole
        bool IsActive
    }

    MEMBERSHIP_LIMIT_GUARD {
        string UserId PK
    }

    BOARD {
        uuid Id PK
        uuid ProjectId FK
        string Name
        bool IsActive
        uint Version
    }

    COLUMN {
        uuid Id PK
        uuid BoardId FK
        string Name
        int Order
        bool IsActive
        uint Version
    }

    STATUS {
        uuid Id PK
        uuid BoardId FK
        string Name
        bool IsActive
        uint Version
    }

    TASK_ITEM {
        uuid Id PK
        uuid BoardId FK
        uuid ColumnId FK
        uuid StatusId FK
        string AssigneeUserId "nullable"
        string Title
        int Order
        datetime DueDate
        bool IsActive
        uint Version
    }
```

Identity and refresh tokens are managed by `AppDbContext`. Kanban aggregates and membership guards are managed by `KanbanDbContext`. Both contexts target the same PostgreSQL database through the same configured connection string, but they normally create independent database connections and use separate EF migration-history tables. Workflows that require atomic changes across both contexts explicitly share a connection and transaction. User identifiers in Kanban data are logical references to Identity because EF relationships do not cross DbContexts.

## Request Flow

```mermaid
sequenceDiagram
    participant Client
    participant Controller as API Controller
    participant Handler as Application Handler
    participant Port as Application Abstraction
    participant Repository as Infrastructure Service
    participant Database as PostgreSQL

    Client->>Controller: HTTP request and bearer token
    Controller->>Handler: Route values and request DTO
    Handler->>Port: Authorized domain operation
    Port->>Repository: Interface implementation
    Repository->>Database: EF Core query or transaction
    Database-->>Repository: Persisted result
    Repository-->>Handler: Domain/read-model result
    Handler-->>Controller: Response DTO
    Controller-->>Client: HTTP status and JSON
```

Controllers remain thin. Handlers coordinate authorization and workflows, domain entities enforce state rules, and repositories provide persistence plus PostgreSQL-specific concurrency and retry behavior.

## Authentication And Session Flow

```mermaid
sequenceDiagram
    participant Browser
    participant API
    participant Identity
    participant Tokens as JWT and Refresh Services
    participant Database

    Browser->>API: Login after email-verified registration
    API->>Identity: Verify credentials
    Identity->>Database: Read or write Identity state
    Identity-->>API: User, roles, and security stamp
    API->>Tokens: Create access and refresh tokens
    Tokens->>Database: Store refresh-token hash
    API-->>Browser: JWT plus secure refresh cookie

    Browser->>API: Refresh with cookie
    API->>Tokens: Validate stamp and rotate token
    Tokens->>Database: Revoke predecessor and store successor
    API-->>Browser: New JWT and replacement cookie

    Browser->>API: Authenticated API request
    API->>Identity: Validate active user
    API-->>Browser: Authorized response
```

Password changes update the Identity security stamp and revoke refresh tokens transactionally. Password changes and resets also invalidate earlier access tokens: bearer validation compares the token's derived credential version with the account's current stamp. Refresh-token replay follows replacement hashes to revoke reachable successors. A hosted cleanup service retains replay evidence for the required validity window while applying an absolute ancestor cutoff.

## Consistency And Concurrency

- PostgreSQL `xmin` is exposed as `Version` for projects, boards, columns, statuses, and tasks.
- Clients return the version on mutations; stale writes produce `409 Conflict`.
- Ordered columns and tasks are persisted with scoped unique constraints and contiguous positions.
- Membership-limit guards serialize changes affecting a user's active-project count.
- Workflows spanning Identity and Kanban state use a shared relational transaction when atomicity is required.
- EF execution strategies retry transient failures and verify exact persisted outcomes after ambiguous commits.
