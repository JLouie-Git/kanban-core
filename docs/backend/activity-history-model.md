# Activity History Model

The Domain layer defines separate immutable `Activity` records for project history and `AccountActivity` records for account history. Project records use historical entity snapshots.

## Project activity record contents

| Data | Meaning |
| --- | --- |
| `Id`, `EventType`, `OccurredAt` | Unique event ID, specific business event, and explicit non-default UTC event timestamp. |
| `Action`, `IsSignificantTaskActivity` | General action and task significance, derived centrally from the event type. |
| `EntityType`, `EntityId`, `Entity` | Affected entity kind, stable ID, and historical name/description where relevant. |
| `ActorUserId` | Stable acting user ID; null means a system-generated event. |
| `Scope` | Project scope for collaboration events; account records use their own model and table. |
| `ProjectId`, `BoardId`, `TaskId` | Hierarchical retrieval keys, derived from the context snapshots. |
| `Project`, `Board`, `Task` | Historical context snapshots, independent of live entities. |
| `ParentCommentId` | Historical root Comment ID for reply events, without a foreign key or content; null for other events and older reply history. |
| `FieldChanges` | Unique field names with previous/new values and optional historical reference labels. |

## Hierarchy rules

| Affected entity | Required context |
| --- | --- |
| Project or project member | Project only. |
| Board, column, or status | Project and board. |
| Task, task comment, or task reply | Project, board, and task. |

- Context IDs are non-empty GUIDs, and context snapshots require historical names.
- Permanent task deletion records `TaskDeleted` with Project and Board context only. Its affected entity snapshot retains the task ID and title; `Task`/`TaskId` are null so the event survives in parent histories independently of the deleted task. Existing task-scoped deletion snapshots remain valid historical data.
- Account records identify users directly with string IDs. A project member is identified by its user ID within its project context, matching the existing composite identity.
- A project, board, or task event's affected entity snapshot must agree with its matching context snapshot.
- Deleting a project or board can be represented by one independent event with that parent's snapshot and ancestor context. Descendant records and live entities are not required.
- These are snapshot values, not navigation properties or foreign-key relationships. Constructing a record does not query or require any entity or account to exist.

## Event classifications

- Construct `Activity` for project history or `AccountActivity` for account history with an `ActivityEventType`. Both use `ActivityEventRules.Classify` for the event’s general action. Project records also retain its affected entity type and task significance. Callers cannot supply conflicting classifications.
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
| User accounts | 1-99 |
| Projects | 100-199 |
| Boards | 200-299 |
| Columns | 300-399 |
| Statuses | 400-499 |
| Tasks | 500-599 |
| Task comments | 600-699 |
| Task replies | 700-799 |
| Project memberships | 800-899 |

## Historical values and actors

- Capture relevant subject/context names and descriptions at the event time. Snapshots and field changes cannot be changed through the model, and the supplied change collection is copied.
- Store field values as strings using a consistent representation at the recording boundary. Null, empty strings, and whitespace are preserved distinctly.
- For reference changes, retain IDs in `OldValue`/`NewValue` and event-time labels in `OldValueLabel`/`NewValueLabel`. For example, a status change can retain both status IDs and their names even if the statuses are later renamed or deleted.
- Reference labels describe changed field values; they must not be used to snapshot the acting user's display name.
- Actor display names are absent from the record. Retrieval must resolve them from current user account information, with a fallback for missing/deleted accounts and system actions.
- Retain a known `ActorUserId` when its account is deleted. Do not replace it with null: null is reserved for a system actor.
- Snapshots should include only relevant historical data; sensitive account values such as passwords, tokens, and verification codes do not belong in history.

## Database storage

- Project records persist in the Kanban-owned `Activities` table; account records persist in the Identity-owned `AccountActivities` table. Both use nullable actor IDs and `jsonb` field changes. Entity snapshots and hierarchy context belong only to project history.
- Historical IDs have no foreign keys to live entities or accounts, so entity deletion preserves activity records, original IDs, and snapshots.
- Both synchronous and asynchronous tracked saves reject updates and individual deletions of existing history. Direct SQL and EF bulk operations bypass this application guard; database access remains trusted.

## Centralized recording

- Inject `IActivityRecorder` and call `Record(RecordActivityRequest)` with the standardized event, subject/context snapshots, and stable actor user ID. Pass null explicitly for system events; no account or display-name lookup runs during recording.
- The recorder assigns a UTC timestamp using `TimeProvider` and stages one immutable `Activity` through `KanbanDbContext` for project events. Account services use the dedicated `AccountActivityRecorder` and `AppDbContext`. It never calls save, opens a transaction, or commits. The business operation owns saving and transaction boundaries.
- Retryable workflows may supply one stable `ActivityId` in `RecordActivityRequest`, reused across attempts. The existing activity primary key enforces uniqueness; `IsRecordedAsync` checks that exact record after an uncertain commit. Other callers can omit the ID to generate one normally.
- For bulk operations, call `Record` separately for each affected entity inside the business operation's unit of work.
- Supply candidate previous/new strings through `ActivityFieldChangeRequest`. Only the exact, case-sensitive field names allowed for that event are retained. Unknown, irrelevant, and authentication fields are excluded, including their labels. Password-change events contain no field values.
- Use module-specific `ActivityFieldNames` constants in both producers and filtering rules, such as `ActivityFieldNames.Task.Outcome` and `ActivityFieldNames.Status.Outcome`. `Common.IsActive` is shared by lifecycle events. Their literal values are persisted history keys and remain stable independently of entity-property renames.
- Equal previous/new values are omitted even when labels differ. Null, empty, and whitespace values remain distinct. Retained duplicate field names or invalid hierarchy context reject the record before staging.
- Account records retain the affected `UserId` directly, without entity snapshots. Profile changes may retain `DisplayName`, `UserName`, `PhoneNumber`, and `EmailConfirmed`; these describe the affected account, not an actor-name snapshot. Email changes record `UserAccountEmailChanged` without field values. New records never retain email addresses; legacy email field changes remain readable.
- Comment/reply subject snapshots retain only their ID; the recorder excludes all comment/reply field changes, including content and labels. Creation, meaningful normalized edits, and supported deletion record significant events in the same save as the mutation. Existing authorized revision history is separate and unchanged.
- Callers must supply only relevant, safe entity/context text and field values, and format values consistently (for example, ISO 8601 dates). The field allowlist does not inspect free text for secrets pasted into an otherwise permitted title or description.
- The recorder and its repository expose creation only; no activity update or individual-delete operation is provided.

## Atomic persistence

- Stage business changes and their activities in the same scoped `KanbanDbContext` before the caller saves. A single `SaveChanges` call uses EF Core's transaction to persist both together; a database constraint failure or optimistic concurrency conflict rolls back that save, including any activity inserts.
- When an operation spans multiple saves, keep them inside the caller's existing transaction and execution strategy. Commit only after all business changes and activities have saved successfully; let failures propagate and roll back the transaction.
- Multiple calls to `Record` can participate in the same save or caller-owned transaction. Recording does not persist anything independently.
- PostgreSQL `xmin` concurrency tokens on business entities remain unchanged. A failed competing update must not leave an activity describing that update.
- Database rollback does not reset EF's tracked entity states. Dispose the failed operation's context or reconcile its tracker before reuse; never save abandoned activities in a later operation.
- Immutability is enforced for tracked application saves, without database triggers that would block authorized cleanup. Activity cleanup is not currently implemented.

## User account operations

- Supported Identity services record account creation, meaningful profile/email changes, email verification, password changes/recovery, and administrator activation/deactivation. Initial registration produces one creation event, without separate initial profile or verification events.
- `AccountActivity` contains only `Id`, `EventType`, derived `Action`, affected `UserId`, nullable `ActorUserId`, UTC `OccurredAt`, and immutable `FieldChanges`. It has no scope/entity snapshots, hierarchy, or task-significance properties.
- `AccountActivityRecorder` filters candidate changes through the account model’s allowlist and excludes email address values. Profile history records only `DisplayName`, `UserName`, `PhoneNumber`, and `EmailConfirmed`. Verification and lifecycle events record their state transition. Password and email-change events contain no field values. Labels and unapproved fields are discarded; direct account model construction rejects unapproved fields, labels, and non-account events. The model accepts legacy email field changes so existing history can still be loaded.
- `AppDbContext` owns `AccountActivities`, including its Identity migration. Account changes and events use the same save or existing Identity transaction, including rollback and retry recovery. `KanbanDbContext` retains its separate `Activities` table. Account storage has its own mapping and contains no Project/Board/Task columns. Non-account events are rejected by the domain model. Both contexts reject tracked history edits/deletions.
- Identity validation failures discard staged events. Failed operations and effective no-ops produce no history. Login attempts, session operations, OTP delivery/verification before registration, and email verification requests are excluded.
- Existing account authorization, credential validation, email verification, and lifecycle safeguards remain unchanged. Direct Identity store/manager writes, seeding, and external SQL do not automatically generate activities.

## Project operations

- Creation records one `ProjectCreated` event with historical Project context; the initial owner and owner membership do not produce separate activities. Meaningful field edits record `ProjectUpdated` with only changed name, description, start date, and end date values. Dates are compared and stored at PostgreSQL microsecond precision and formatted as invariant round-trip strings.
- Deactivation records `ProjectDeactivated`. Owner and administrator reactivation record `ProjectActivated`, preserving the initiating actor and the previous/new active state. There is no separate Project restoration operation. Existing no-op responses and membership-limit rules remain in effect.
- Creation, field updates, and deactivation use `IKanbanUnitOfWork` to save Project changes and history together. Reactivation retains its repository-owned transaction and membership guard locks; an optional recording callback stages history after activation and before the same save. The callback uses the Project loaded for the successful attempt.
- Owner and administrator transfers record one `ProjectOwnershipTransferred` event. The `OwnerUserId` field retains previous/new user IDs from the successful transaction attempt, without name snapshots; resolve both owners and the actor through current user profiles. The historical Project context is retained. Transfer-induced membership additions, role changes, reactivation, and deactivation do not generate separate membership events.
- Transfer recording runs after domain mutation and before saving inside the existing serializable transaction, preserving target-user rechecks and demoted-owner membership guards. Failed transfers and same-owner requests produce no history and retain existing error behavior.
- Retryable operations reuse a stable activity ID and verify that record after an uncertain commit, even if the Project subsequently changes. Failed operations clear abandoned history and mutations. Direct repository saves, internal date changes, and membership operations do not create Project activities. Project details and active-state changes are the other supported governance changes; there is no separate governance configuration workflow.

## Membership operations

- Single and bulk add handlers record `MembershipAdded` only for successfully added users. Initial owner membership does not produce an event. Explicit removal records `MembershipRemoved`, and explicit rejoin records `MembershipActivated`.
- The subject ID is the affected user's ID within the retained Project context. Both actor and affected member use stable user references, without display-name snapshots; retrieval must resolve current names even after membership ends, with a fallback for missing accounts.
- Add/remove events retain `ProjectRole` as null-to-role or role-to-null. Reactivation records `IsActive` from `False` to `True`. `MembershipRoleChanged` supports previous/new `ProjectRole` values in the recorder. Project membership roles change only through project ownership transfer; there is no separate member-role editing workflow. Ownership transfers are excluded from this membership recording scope.
- Add/rejoin recording callbacks run inside the existing guarded membership transaction after mutation and before saving. Each bulk item has its own transaction and stable activity ID. Explicit removal uses `IKanbanUnitOfWork`. Failed operations leave no history, and retry/commit recovery verifies the exact activity ID.
- Project/account lifecycle side effects and direct repository/domain writes do not generate separate membership activities. Activity records have no live membership foreign key, so leaving or deleting a membership does not remove history.

## Task creation

- The creation handler records one `TaskCreated` activity directly, alongside task creation inside `IKanbanUnitOfWork`. The repository performs ordering and task persistence without receiving activity callbacks.
- The unit of work owns the serializable transaction, retries, and uncertain-commit verification. Task ordering joins that transaction; the handler saves the activity before the unit of work commits. Failed attempts roll back task, ordering, completion, and history changes together.
- Each attempt reloads Project/Board context and rechecks access, active state, duplicate titles, and assignee eligibility. Historical Project/Board names therefore reflect the successful attempt. Immutable request values and task/activity identifiers remain stable across retries.
- Retries reset the requested order and record history again after clearing failed tracked state. Commit verification checks the stable activity ID to avoid replaying an already committed operation, even if the task has since been deleted.
- Successful creation retains the original task title and Project/Board names without field-level initialization events. Notifications are sent after the unit of work completes.

## Task detail updates

- A task edit that keeps the same status records one `TaskUpdated` activity for meaningful changes to `Title`, `Description`, `AssigneeUserId`, and `DueDate`. Values are compared after existing request normalization; unchanged fields are omitted. Effective no-ops retain the existing validation response and produce no history.
- Field changes capture previous/new values; assignment changes also snapshot the current display name (falling back to username or ID) for each referenced assignee. UTC due dates are truncated to PostgreSQL's microsecond precision before comparison and saving, and use invariant round-trip formatting in history. Task, Board, and Project names are captured in the same workflow attempt.
- An edit combining status and detail changes records one `TaskStatusChanged` activity containing both the workflow transition and changed details, instead of an additional `TaskUpdated` activity.
- The update handler uses `IKanbanUnitOfWork` and the existing repository outcome handling to save task changes and history atomically. Failed saves and unresolved version conflicts roll back and clear abandoned tracked changes. Retries reload context and preserve the request's original version; frontend three-way comparison and conflict resolution remain unchanged.
- Commit verification uses the exact activity ID for both detail and status edits. Each retry still requires authorization. Notifications are sent after commit.

## Task workflow transitions

- Cross-column movement records one `TaskMoved` activity with previous/new column IDs and historical names. Sibling order shifts and same-column ordering do not create movement activities.
- Status transitions record one `TaskStatusChanged` activity with previous/new status IDs and names. Outcome changes retain `None`, `Completed`, `Cancelled`, or `Rejected` values, including transitions between terminal outcomes and reopening.
- Changes to a status's configured outcome automatically reevaluate its assigned active and inactive tasks. Each affected task receives one outcome transition activity, even though its status ID remains the same. Outcome labels preserve the status names before and after the configuration edit.
- Automatic task `FinishedAt` and board `FinishedAt` changes are stored as `FinishedAt` and `BoardFinishedAt` changes within workflow activities. A shared board effect appears only once when one configuration edit affects several tasks. Timestamp reconciliation alone never creates a workflow activity. There is no separate `CompletedAt` property in the current model.
- Workflow snapshots are read within the same serializable transaction as the business writes. Activities use stable IDs across retries, and uncertain commits verify those exact records. Failed operations, cancellation, and effective no-ops leave no history.
- User-triggered transitions, including their automatic effects, carry the initiating user's stable ID. The shared workflow recorder accepts a null actor for system-initiated operations; no background workflow scheduler currently exists. Actor display names are never stored. Historical task, column, status, board, and project names remain independent of live entities and actor accounts.
- Recording is integrated into task update, task position, and status update handlers. Direct repository saves and external SQL do not create workflow history.

### Shared workflow transactions

- `IKanbanUnitOfWork.ExecuteAsync` coordinates writes in the scoped Kanban DbContext. Stage and save every workflow write inside its operation, because retries clear tracked state and replay the operation.
- The unit of work explicitly registers its owned transaction. Task creation/movement, Column reordering/deletion, and Status reordering join only that transaction and never commit, roll it back, or independently retry it. Unrecognized caller-owned transactions are rejected before those writes; standalone repository calls retain their existing transaction path.
- Supply a verification query that identifies the committed operation using stable IDs. Reload or reset mutable entities on retries, and send external notifications only after successful execution.
- Database-dependent snapshots and checks belong inside each attempt. Preserve the caller's original concurrency version when retrying versioned mutations; refreshing state must not silently replace it with a newer version.
- Unit-of-work `SaveChangesAsync` requires its owned transaction and persists pending changes without committing. A failed or cancelled workflow clears abandoned tracked changes before returning the error.
- Participation covers Project creation, field updates and deactivation, Board creation, field updates, activation/deactivation, Column and Status creation/renaming/lifecycle/reordering/deletion, task creation, detail/status updates, column movement, and status configuration updates. Other repository-owned workflows retain their existing transaction handling; operations using additional contexts or direct SQL must share the intended transaction.

## Activity history retrieval

- `GET /api/projects/{projectId}/activities` accepts `pageSize` (default 20, range 1–100) and an optional opaque `cursor`. Results sort by UTC event time and activity ID, both descending.
- Responses contain `items`, `hasMore`, and `nextCursor`. Continue by sending the returned cursor (URL-encoded) with the same resource and filters; page size may change. Empty and final pages return `hasMore: false` and `nextCursor: null`. Invalid or incompatible cursors return HTTP 400. Keyset pagination uses timestamp/ID positioning, so newer inserts do not shift older pages. Existing scope/time/ID indexes support retrieval without offset scans or total-count queries. Page numbers and totals are not returned.
- The handler applies the existing project read policy before querying history: owner or active membership is required, with inactive projects readable only by their owner. Former membership alone does not grant access.
- The read repository resolves actors, affected members, and previous/new owners from current Identity profiles in one lookup per page. Membership and account active state do not filter name resolution. System actors return a null user ID and `System` display name. Missing accounts return `Deleted User` while retaining the recorded user ID; lookup failures propagate rather than producing that fallback. Each resolved user includes a separate nullable current `Email` so clients can show the display name above the email. Existing accounts resolve labels using display name, then username, then email; if all are missing or blank, they return `No Display Name`. System and missing-account responses have a null email. Emails are resolved at read time and are never copied into activity history.
- Board history uses `GET /api/projects/{projectId}/boards/{boardId}/activities`; task history uses `GET /api/boards/{boardId}/tasks/{taskId}/activities`. Both share the project response contract, pagination, and ordering. Authorization follows the corresponding resource read policy and requires a matching live parent/resource. Project and board histories include descendant events carrying their context; task history includes its comment/reply events. Empty histories return an empty page.
- All three endpoints share optional server-side filters. Filters combine with AND within the authorized scope and apply before pagination. No filters returns the unfiltered scoped history; no matches returns empty `items`, `hasMore: false`, and `nextCursor: null`.

  | Parameter | Behavior |
  |---|---|
  | `actorUserId` | Exact stable actor ID, including a deleted account's ID; never a display name. Blank values are invalid. |
  | `systemOnly` | Defaults to `false`; `true` selects events with a null actor ID. Cannot be combined with `actorUserId`. |
  | `eventType` | One defined `ActivityEventType` name or numeric value. A valid event absent from this scope returns no matches. |
  | `startAt` | Optional inclusive UTC lower bound: `OccurredAt >= startAt`. |
  | `endAt` | Optional exclusive UTC upper bound: `OccurredAt < endAt`. |

- Send timestamps with zero UTC offset (`Z` or URL-encoded `+00:00`). Nonzero offsets, malformed values, undefined events, and ranges with `startAt >= endAt` return HTTP 400. Either timestamp can be supplied alone. Choose a date and a time in 30-minute increments: bounds must fall on `HH:00` or `HH:30`, with zero seconds and fractions (for example, `2026-11-01T09:30:00Z`). Other times return HTTP 400. This restricts filter inputs only; activity timestamps retain their original precision and are compared against the bounds without rounding. A range may span any number of half-hour intervals and multiple dates. Authorization and matching-parent checks still run even when filters would return no matches.

  ```http
  GET /api/projects/{projectId}/activities?actorUserId={userId}&eventType=TaskUpdated&startAt=2026-10-01T00:00:00Z&endAt=2026-11-01T00:00:00Z&pageSize=20
  ```

- Responses preserve historical entity/context snapshots and field changes. Resolving names never updates stored history or rewrites historical reference labels.

### Account history retrieval

- Account history uses `GET /api/me/activities` and `GET /api/admin/users/{userId}/activities`, with the same filter validation and cursor pagination rules. The self-service endpoint derives its account ID from authentication; the administrator endpoint checks current active system administrator status before looking up the account, including deactivated targets. Project roles grant no account-history access.
- Account retrieval queries Identity's `AccountActivities` independently of project history. Cursors are account/scope/filter bound. Responses include approved historical changes and current actor ID, display name, and nullable email, with `System`/`Deleted User` fallbacks. Actor emails come from current profiles in both personal and administrator history. Historical field values retain their recorded content.

## Limitations

- Account history records only the account workflows documented above.
