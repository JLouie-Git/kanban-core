## 1) ERD — Core Data Model (Phase 1)
```mermaid
erDiagram
  PROJECT ||--o{ BOARD : has
  BOARD ||--o{ COLUMN : has
  COLUMN ||--o{ TASKITEM : has
  PROJECT ||--o{ PROJECTMEMBER : has
  USER ||--o{ PROJECTMEMBER : joins
  USER ||--o{ TASKITEM : assigned

  PROJECT {
    uuid Id PK
    string Name
    string Description
    string OwnerUserId FK
    datetime CreatedAt
    datetime UpdatedAt
  }

  BOARD {
    uuid Id PK
    uuid ProjectId FK
    string Name
    datetime CreatedAt
  }

  COLUMN {
    uuid Id PK
    uuid BoardId FK
    string Name
    int Order
  }

  TASKITEM {
    uuid Id PK
    uuid ColumnId FK
    string Title
    string Description
    string AssigneeUserId FK
    int Order
    string Status
    datetime DueDate
    datetime CreatedAt
    datetime UpdatedAt
  }

  PROJECTMEMBER {
    uuid ProjectId PK,FK
    string UserId PK,FK
    string ProjectRole
    datetime JoinedAt
  }

  USER {
    string Id PK
    string Email
  }
```

## 2) HLD — System Components
```mermaid
flowchart LR
  Client[Web / Desktop Client]
  Api[KanbanCore.Api]
  App[KanbanCore.Application]
  Infra[KanbanCore.Infrastructure]
  Db[(PostgreSQL)]
  Id[ASP.NET Identity]

  Client --> Api
  Api --> App
  App --> Infra
  Infra --> Db
  Api --> Id
  Id --> Db
```

## 3) HLD — Request Flow
```mermaid
sequenceDiagram
  participant Client
  participant Api as KanbanCore.Api
  participant App as KanbanCore.Application
  participant Infra as KanbanCore.Infrastructure
  participant Db as PostgreSQL

  Client->>Api: HTTP Request
  Api->>App: Use case / service
  App->>Infra: DbContext / repo
  Infra->>Db: EF query
  Db-->>Infra: Result
  Infra-->>App: Result
  App-->>Api: DTO
  Api-->>Client: HTTP Response
```

## 4) HLD — Authentication Flow
```mermaid
flowchart TD
  Client -->|POST /register| Api
  Api --> UserManager
  UserManager --> Db

  Client -->|POST /login| Api
  Api --> PasswordCheck
  PasswordCheck --> Db
  Api -->|JWT| Client
```