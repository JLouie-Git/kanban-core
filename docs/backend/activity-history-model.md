# Activity History Model

The Domain layer defines immutable activity records and snapshots.

## Record contents

| Data | Meaning |
| --- | --- |
| `Id`, `Action`, `OccurredAt` | Unique event ID, type of change, and explicit non-default UTC event timestamp. |
| `EntityType`, `EntityId`, `Entity` | Affected entity kind, stable ID, and historical name/description where relevant. |
| `ActorUserId` | Stable acting user ID; null means a system-generated event. |
| `Scope` | User account or project scope, determined by affected entity type. |
| `ProjectId`, `BoardId`, `TaskId` | Hierarchical retrieval keys, derived from the context snapshots. |
| `Project`, `Board`, `Task` | Historical context snapshots, independent of live entities. |
| `FieldChanges` | Unique field names with previous/new values and optional historical reference labels. |

## Hierarchy rules

| Affected entity | Required context |
| --- | --- |
| User account | None; project, board, and task context are prohibited. |
| Project or project member | Project only. |
| Board, column, or status | Project and board. |
| Task or task comment | Project, board, and task. |

- Context IDs are non-empty GUIDs, and context snapshots require historical names.
- User account IDs are strings. A project member is identified by its user ID within its project context, matching the existing composite identity.
- A project, board, or task event's affected entity snapshot must agree with its matching context snapshot.
- Deleting a project or board can be represented by one independent event with that parent's snapshot and ancestor context. Descendant records and live entities are not required.
- These are snapshot values, not navigation properties or foreign-key relationships. Constructing a record does not query or require any entity or account to exist.

## Historical values and actors

- Capture relevant subject/context names and descriptions at the event time. Snapshots and field changes cannot be changed through the model, and the supplied change collection is copied.
- Store field values as strings using a consistent representation at the recording boundary. Null, empty strings, and whitespace are preserved distinctly.
- For reference changes, retain IDs in `OldValue`/`NewValue` and event-time labels in `OldValueLabel`/`NewValueLabel`. For example, a status change can retain both status IDs and their names even if the statuses are later renamed or deleted.
- Reference labels describe changed field values; they must not be used to snapshot the acting user's display name.
- Actor display names are absent from the record. Retrieval must resolve them from current user account information, with a fallback for missing/deleted accounts and system actions.
- Retain a known `ActorUserId` when its account is deleted. Do not replace it with null: null is reserved for a system actor.
- Snapshots should include only relevant historical data; sensitive account values such as passwords, tokens, and verification codes do not belong in history.

## Limitations

- Activity storage, retrieval APIs, and recording from business workflows are not currently implemented.
- The model does not change the database schema.
