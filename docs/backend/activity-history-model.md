# Activity History Model

The Domain layer defines immutable activity records and snapshots.

## Record contents

| Data | Meaning |
| --- | --- |
| `Id`, `EventType`, `OccurredAt` | Unique event ID, specific business event, and explicit non-default UTC event timestamp. |
| `Action`, `IsSignificantTaskActivity` | General action and task significance, derived centrally from the event type. |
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
| Task, task comment, or task reply | Project, board, and task. |

- Context IDs are non-empty GUIDs, and context snapshots require historical names.
- User account IDs are strings. A project member is identified by its user ID within its project context, matching the existing composite identity.
- A project, board, or task event's affected entity snapshot must agree with its matching context snapshot.
- Deleting a project or board can be represented by one independent event with that parent's snapshot and ancestor context. Descendant records and live entities are not required.
- These are snapshot values, not navigation properties or foreign-key relationships. Constructing a record does not query or require any entity or account to exist.

## Event classifications

- Construct `Activity` with an `ActivityEventType`. `ActivityEventRules.Classify` determines its general action, affected entity type, and task significance; callers cannot supply conflicting classifications.
- General actions are `Created`, `Updated`, `Deleted`, `Activated`, `Deactivated`, `Restored`, and `Moved`.
- Specific events distinguish account profile/password/email changes, project and board lifecycle changes, column/status reordering, task moves/status/assignee/due-date changes, comment/reply operations, and membership additions/removals/role/active-state changes.
- Membership events use `ProjectMember`; comments and replies use distinct `TaskComment` and `TaskReply` entity types.
- `Restored` is a distinct history classification from `Activated`; defining the event does not expose a restoration workflow.

| Task-related events | Significant task activity |
| --- | --- |
| Task creation and reordering | No: routine history alone does not qualify as significant activity. |
| Task edits, movement, status, assignee, due date, activation, deactivation, restoration, and deletion | Yes. |
| Comment and reply creation, editing, and deletion | Yes. |
| Account, project, board, column, status, and membership events | No: these describe other entity levels. |

- Significance does not inspect names, descriptions, or field-change text. Events sharing a general action can differ: task creation is routine, while comment creation is significant; task reordering is routine, while a task move is significant.
- New event types require explicit stable enum values and a classification rule. Unknown/unclassified events throw rather than silently becoming routine.
- Classification does not enforce deletion restrictions or alter existing deletion rules.
- Event IDs reserve numeric ranges by module. Add events within their module's range without renumbering existing events; these IDs are stored as integers in history.

| Module | Event ID range |
| --- | --- |
| User accounts | 1–99 |
| Projects | 100–199 |
| Boards | 200–299 |
| Columns | 300–399 |
| Statuses | 400–499 |
| Tasks | 500–599 |
| Task comments | 600–699 |
| Task replies | 700–799 |
| Project memberships | 800–899 |

## Historical values and actors

- Capture relevant subject/context names and descriptions at the event time. Snapshots and field changes cannot be changed through the model, and the supplied change collection is copied.
- Store field values as strings using a consistent representation at the recording boundary. Null, empty strings, and whitespace are preserved distinctly.
- For reference changes, retain IDs in `OldValue`/`NewValue` and event-time labels in `OldValueLabel`/`NewValueLabel`. For example, a status change can retain both status IDs and their names even if the statuses are later renamed or deleted.
- Reference labels describe changed field values; they must not be used to snapshot the acting user's display name.
- Actor display names are absent from the record. Retrieval must resolve them from current user account information, with a fallback for missing/deleted accounts and system actions.
- Retain a known `ActorUserId` when its account is deleted. Do not replace it with null: null is reserved for a system actor.
- Snapshots should include only relevant historical data; sensitive account values such as passwords, tokens, and verification codes do not belong in history.

## Database storage

- Records persist in PostgreSQL's `Activities` table, with nullable context and actor IDs and `jsonb` snapshots and field changes.
- Historical IDs have no foreign keys to live entities or accounts, so entity deletion preserves activity records, original IDs, and snapshots.
- Both synchronous and asynchronous tracked saves reject updates and individual deletions of existing history. Direct SQL and EF bulk operations bypass this application guard; database access remains trusted.

## Centralized recording

- Inject `IActivityRecorder` and call `Record(RecordActivityRequest)` with the standardized event, subject/context snapshots, and stable actor user ID. Pass null explicitly for system events; no account or display-name lookup runs during recording.
- The recorder assigns a UTC timestamp using `TimeProvider` and stages one immutable record in the shared Kanban DbContext. It never calls save, opens a transaction, or commits. The business operation owns saving and transaction boundaries.
- Retryable workflows may supply one stable `ActivityId` in `RecordActivityRequest`, reused across attempts. The existing activity primary key enforces uniqueness; `IsRecordedAsync` checks that exact record after an uncertain commit. Other callers can omit the ID to generate one normally.
- For bulk operations, call `Record` separately for each affected entity inside the business operation's unit of work.
- Supply candidate previous/new strings through `ActivityFieldChangeRequest`. Only the exact, case-sensitive field names allowed for that event are retained. Unknown, irrelevant, and authentication fields are excluded, including their labels. Password-change events contain no field values.
- Equal previous/new values are omitted even when labels differ. Null, empty, and whitespace values remain distinct. Retained duplicate field names or invalid hierarchy context reject the record before staging.
- Account subject snapshots retain only their ID. Subject profile changes may retain `DisplayName`, `UserName`, and `Email`; these describe the affected account, not an actor-name snapshot.
- Callers must supply only relevant, safe entity/context text and field values, and format values consistently (for example, ISO 8601 dates). The field allowlist does not inspect free text for secrets pasted into an otherwise permitted title or description.
- The recorder and its repository expose creation only; no activity update or individual-delete operation is provided.

## Atomic persistence

- Stage business changes and their activities in the same scoped `KanbanDbContext` before the caller saves. A single `SaveChanges` call uses EF Core's transaction to persist both together; a database constraint failure or optimistic concurrency conflict rolls back that save, including any activity inserts.
- When an operation spans multiple saves, keep them inside the caller's existing transaction and execution strategy. Commit only after all business changes and activities have saved successfully; let failures propagate and roll back the transaction.
- Multiple calls to `Record` can participate in the same save or caller-owned transaction. Recording does not persist anything independently.
- PostgreSQL `xmin` concurrency tokens on business entities remain unchanged. A failed competing update must not leave an activity describing that update.
- Database rollback does not reset EF's tracked entity states. Dispose the failed operation's context or reconcile its tracker before reuse; never save abandoned activities in a later operation.
- Immutability is enforced for tracked application saves, without database triggers that would block authorized cleanup. Activity cleanup is not currently implemented.

## Task creation

- The creation handler records one `TaskCreated` activity directly, alongside task creation inside `IKanbanUnitOfWork`. The repository performs ordering and task persistence without receiving activity callbacks.
- The unit of work owns the serializable transaction, retries, and uncertain-commit verification. Task ordering joins that transaction; the handler saves the activity before the unit of work commits. Failed attempts roll back task, ordering, completion, and history changes together.
- Each attempt reloads Project/Board context and rechecks access, active state, duplicate titles, and assignee eligibility. Historical Project/Board names therefore reflect the successful attempt. Immutable request values and task/activity identifiers remain stable across retries.
- Retries reset the requested order and record history again after clearing failed tracked state. Commit verification checks the stable activity ID to avoid replaying an already committed operation, even if the task has since been deleted.
- Successful creation retains the original task title and Project/Board names without field-level initialization events. Notifications are sent after the unit of work completes.

## Task detail updates

- A successful task edit records one `TaskUpdated` activity for meaningful changes to `Title`, `Description`, `AssigneeUserId`, and `DueDate`. Values are compared after existing request normalization; unchanged fields are omitted. Effective no-ops retain the existing validation response and produce no history.
- Field changes capture previous/new values; assignment changes also snapshot the current display name (falling back to username or ID) for each referenced assignee. UTC due dates are truncated to PostgreSQL's microsecond precision before comparison and saving, and use invariant round-trip formatting in history. Task, Board, and Project names are captured in the same workflow attempt.
- Status transitions, column movement, ordering, terminal outcomes, and automatic task/board completion timestamps are excluded from field-update activities. An edit combining status and detail changes records only the detail changes in this activity.
- The update handler uses `IKanbanUnitOfWork` and the existing repository outcome handling to save task changes and history atomically. Failed saves and unresolved version conflicts roll back and clear abandoned tracked changes. Retries reload context and preserve the request's original version; frontend three-way comparison and conflict resolution remain unchanged.
- Commit verification uses the exact activity ID for detail edits and the written task version for status-only edits. Version verification checks persistence independently of current project access; each update attempt still requires authorization. Notifications are sent after commit.

### Shared workflow transactions

- `IKanbanUnitOfWork.ExecuteAsync` coordinates writes in the scoped Kanban DbContext. Stage and save every workflow write inside its operation, because retries clear tracked state and replay the operation.
- The unit of work explicitly registers its owned transaction. Task creation joins only that transaction and never commits, rolls it back, or independently retries it. Unrecognized caller-owned transactions are rejected before task writes; standalone repository calls retain their existing transaction path.
- Supply a verification query that identifies the committed operation using stable IDs. Reload or reset mutable entities on retries, and send external notifications only after successful execution.
- Database-dependent snapshots and checks belong inside each attempt. Preserve the caller's original concurrency version when retrying versioned mutations; refreshing state must not silently replace it with a newer version.
- Unit-of-work `SaveChangesAsync` requires its owned transaction and persists pending changes without committing. A failed or cancelled workflow clears abandoned tracked changes before returning the error.
- Participation currently covers task creation and detail updates. Other repository-owned workflows retain their existing transaction handling until explicitly adapted; operations using additional contexts or direct SQL must share the intended transaction.

## Limitations

- Retrieval APIs and recording from other business workflows are not currently implemented.
