# Board Real-time Infrastructure

SignalR provides best-effort change notifications. REST APIs and PostgreSQL remain authoritative.

## Connection and subscriptions

| Item | Behavior |
| --- | --- |
| Endpoint | `/api/hubs/kanban` |
| Authentication | Existing access JWT; active-account and credential-version checks apply |
| Browser transport | WebSocket/SSE query tokens are accepted only at the exact hub endpoint; negotiation and REST require bearer headers |
| Token expiration | Server closes connections when their authenticated token expires; reconnect uses the client's current in-memory JWT |
| `JoinBoard(boardId)` | Reuses REST board-read rules; one active board per connection; switching boards leaves the previous board |
| `LeaveBoard(boardId)` | Idempotent; callers may always leave their subscription |
| Disconnect | Removes the connection subscription; SignalR removes transport groups |
| Denied joins | Missing and inaccessible boards return the same neutral error |

- Group membership routes notifications; it never grants permission to read or change REST resources.
- Hub invocations revalidate account activity and credential version.
- Publishing revalidates credentials and board-read permission, removes rejected subscriptions, and targets only the authorized connections from that board's subscription snapshot.
- A denied repeat join removes that board's existing subscription. Detected revocation during publishing sends `BoardSubscriptionRevoked` with only the previously subscribed board ID.
- Every successful join creates a distinct subscription generation. Group changes and delivery are serialized per connection; stale authorization results cannot remove or notify a newer subscription.
- Transport deliveries run independently, with up to ten in flight per notification. A slow or failed recipient does not stop the others; database authorization checks remain sequential because they share a scoped database context. Caller cancellation propagates, and publication waits for all started deliveries to finish.
- Credentials and board access are checked after a delivery slot is acquired, so permission changes while waiting in the delivery queue apply before sending. Database checks are serialized across recipients and concurrent publications on the same scoped notifier to protect its shared database context; the authorization gate is disposed with that scope.
- After a delivery slot is acquired, each recipient has a ten-second deadline covering its authorization checks, connection-gate wait, send, or revocation cleanup. Cancellation-aware operations release their slot on timeout so queued recipients can proceed. A timed-out notification may be missed; clients reload authoritative state through REST.
- Revocation is detected on a new join or notification publication; membership mutations do not immediately sweep idle subscriptions. REST checks apply immediately on subsequent resource requests.
- Authorization changes can race an already-authorized delivery, as with an already-authorized REST request.

## Notification contract

### Layer ownership

- **Application:** `Common/Abstractions/IBoardChangeNotifier.cs` defines the publishing port; `Features/Boards/BoardResourceChanged.cs` defines the shared board notification record. Board permission rules remain in the existing `BoardReadAccessService`.
- **API:** `Realtime/` owns the SignalR hub, transport filter, connection subscription state, and notification adapter. These classes delegate permission checks to Application and credential validation to the existing authentication integration.
- **Background delivery:** `HostedServices/BoardNotificationHostedService.cs` hosts the notification workers; the coalescing queues remain in `Realtime/`.
- **Composition:** `Api/Startup/RealtimeExtensions.cs` registers SignalR, its adapters, and separate column, status, task, and comment instances of the generic notification queue and worker; `Program.cs` maps the endpoint.
- **Domain and Infrastructure:** retain their existing responsibilities and dependencies. Neither depends on API or SignalR contracts.

The server emits `BoardResourceChanged` with these JSON fields:

| Field | Purpose |
| --- | --- |
| `eventId` | Unique notification identifier; reuse it when retrying the same event |
| `boardId` | Board whose REST state should be refreshed |
| `resourceType` | Resource category, for example `task`, `column`, `status`, or `board` |
| `resourceId` | Optional resource identifier |
| `changeType` | Change metadata, for example `created`, `updated`, or `deleted` |
| `occurredAt` | UTC timestamp |

- Payloads contain no entity collections, tokens, or user profile information.
- Application workflows can inject `IBoardChangeNotifier` and call `NotifyAsync` after a successful commit. For column, status, task, and comment changes, the API enqueues the hint without awaiting client delivery; a hosted worker delivers it using a fresh dependency-injection scope.
- Delivery includes the originating connection. Clients invalidate/refetch REST queries and must not append entities from notification payloads.
- Column mutations publish `BoardColumnsChanged` after successful persistence, including create, rename, deactivate, restore, permanent delete, and reorder. Status mutations also publish `BoardStatusesChanged`; task mutations publish `BoardTasksChanged`; board mutations do not currently publish notifications.
- Publication failures are logged and do not turn a committed mutation into a failed REST response. Caller cancellation still propagates.

### Task notifications

- `BoardTasksChanged` contains only `projectId`, `boardId`, `taskId`, and `reason` (`created`, `updated`, `reactivated`, `deactivated`, `deleted`, or `moved`). No task object is transmitted.
- Creation, detail/status/assignee changes, activation/deactivation, movement/reordering, and permanent deletion publish after successful persistence, including the transaction commit for ordered operations. Failed validation, authorization, or persistence does not publish.
- A separate task queue and worker reuse the bounded, coalesced background delivery described below. Intermediate task IDs and reasons can be omitted; every hint reloads the whole board workspace through REST.
- All authorized sessions of the affected board, including the sender, reload tasks, statuses, columns, and board metadata. Open task details are also refreshed. Detail refreshes wait until editing or saving ends, preserving drafts and their original concurrency version.
- Task hints received within a fixed 50 ms window share one REST workspace refresh, including hints for different tasks or workflow reasons. Continuous notifications cannot extend the window indefinitely. A hint immediately invalidates older workspace, column, and status reads; delayed results and errors cannot replace the newer state. Navigation cancels scheduled refreshes.
- Ordinary realtime workspace refreshes wait while a task or column is being dragged or its drop mutation is pending. Repeated hints share one pending refresh, applied after drop or cancellation. A workspace response already in flight at drag start is invalidated and refreshed after the interaction. Subscription revocation still clears the workspace immediately.
- Dragging retains the task's original concurrency version. If another user changes that same task, the drop can return a concurrency conflict; existing recovery reloads the latest task data instead of overwriting the other user's change.
- Task finalization and reopening follow the assigned status's `Outcome` and update `FinishedAt`. Task changes, including activation/deactivation, reevaluate board finalization: a board is `Finished` when it has at least one active task and all active tasks have terminal outcomes (`Completed`, `Cancelled`, or `Rejected`). The REST workspace refresh retrieves the resulting task and board state. See [Task Outcomes and Board Finalization](README.md#task-outcomes-and-board-finalization) for timestamp and transition rules.
- Move, reorder, and combined move/reorder use the same `moved` reason; status changes use `updated`. Moving a task does not change its status. A status named `Done` has no special completion behavior.

### Status notifications

- `BoardStatusesChanged` contains only `projectId`, `boardId`, and `reason` (`created`, `updated`, `deactivated`, `reactivated`, `deleted`, or `reordered`). No status collection is transmitted.
- Create, rename, deactivate/reactivate, and permanent delete publish only after successful persistence. Validation, authorization, and persistence failures do not publish.
- Columns and statuses share `BoardNotificationQueue<TNotification>` and `BoardNotificationHostedService<TNotification>`, with a separate queue and worker registration for each payload type. Coalescing a status hint cannot overwrite a column hint for the same board. Both use the capacity, background delivery, and timeout behavior below. Enqueueing after commit is independent of request cancellation.
- All authorized sessions viewing the affected board, including the sender, reload statuses, tasks, and board metadata through the existing REST workspace APIs. Repeated hints are safe; editor drafts and displayed data are preserved during ordinary reloads.
- Status reordering publishes `BoardStatusesChanged` with reason `reordered` after the order commits. Clients reload the existing REST workspace, including status order and dependent task/board state, without implementing outcome rules in SignalR.

### Column notifications

| Field | Purpose |
| --- | --- |
| `projectId` | Project containing the affected board |
| `boardId` | Board whose columns should be reloaded |
| `reason` | `created`, `updated`, `deleted`, `restored`, or `reordered`; deactivation and permanent deletion both use `deleted` |

- Delivery reuses the existing board subscription registry and authorization checks, including all authorized sessions of the originating user.
- Validation, access, and persistence failures do not publish column notifications. Reorder and permanent deletion publish only after their repository transactions complete.
- Post-commit enqueueing uses a token independent of request cancellation. The bounded in-memory queue tracks up to 256 boards, including active publications. Each board retains only its latest pending hint; repeated mutations on that board do not consume additional queue slots. When capacity is full, hints for additional boards are dropped and logged without delaying or failing the successful REST response.
- Up to four boards publish concurrently, each using its own dependency-injection scope. Publications for the same board run one at a time; any pending hint is scheduled after the active publication finishes. Coalescing can omit intermediate reasons because every hint reloads authoritative REST state.
- Subscribers are revalidated at delivery time. Each publication has one 10-second cancellation deadline covering all recipient batches, linked to application shutdown; existing recipient deadlines also apply. Transport failures are logged without changing the committed REST result.
- Clients reload the existing REST workspace, including columns and their tasks, for every column notification regardless of `reason`. Notifications for other boards are ignored. No column entities or collections are transmitted.
- Column notifications have no event ID; repeated hints safely trigger REST reloads. Local column refreshes invalidate pending workspace results and errors while preserving displayed data and editor drafts. Superseded local refreshes wait for the latest column result, so task-movement recovery validates current versions. Genuine current refresh failures retain the existing error handling.
- After subscription failure or workspace-load failure, local column refreshes reload the complete workspace through REST. Board metadata and access must be restored before columns can be displayed again.
- Mutation-error recovery also reloads the complete workspace when it has been cleared; a board summary alone cannot restore columns and task statuses.
- Local column refreshes and mutation-recovery summary reads are scoped to the currently viewed board; completing an old board mutation after navigation cannot replace the destination board's workspace.
- Mutation-recovery summary results and errors are discarded when a newer workspace or column refresh starts, preserving the newer board state and access outcome.
- Accepted mutation-recovery summaries invalidate older workspace and column reads, so delayed responses cannot restore outdated board access or overwrite recovery errors.
- Waiting local refreshes switch to the newest request as soon as they are superseded; a stalled older request cannot delay task-movement recovery once current REST data is available.
- Workspace and local status refreshes coordinate status versions. A delayed column-triggered workspace reload preserves newer locally refreshed statuses; superseded local status responses and errors cannot overwrite the newer workspace outcome.

### Task comment notifications

- `TaskCommentsChanged`: `{ "projectId": "guid", "boardId": "guid", "taskId": "guid", "reason": "created" }`.
- Reasons: `created`, `updated`, `deleted`, for both comments and replies. Payloads contain no comment content.
- Successful persistence publishes to authorized board subscribers, including the originating connection. Failed operations publish nothing; notification failures do not invalidate committed changes.
- The existing bounded queue and workers coalesce comment hints per board and task, retaining changes to separate tasks independently.
- Only the viewed task reloads comment pages and expanded threads through REST; reconnection also refreshes comments. Pagination, thread choices, and drafts are preserved. Locally retained comments and replies are also revalidated after notifications and subsequent local mutations; root snapshots include reply counts so new threads can be discovered before older pages are loaded.
- Editors check their comment's REST version and display conflict controls for remote edits/deletions. Reload explicitly replaces a draft. Comment hints do not invalidate task-detail reads or task edits.

## Frontend lifecycle

- `BoardRealtimeService` provides `connect`, `disconnect`, `joinBoard`, `leaveBoard`, and `subscribe`.
- `useBoardRealtime(boardId, onInvalidate)` manages the active board subscription for a workspace component. It disconnects on unmount, logout, board changes, or session-generation changes.
- The board workspace reloads REST state on notifications, reconnection, or subscription failure. Ordinary refreshes preserve displayed data and editor drafts while loading. Subscription failure immediately clears displayed data and closes editors/details; failed REST reloads also clear data and close editors/details.
- Operations are serialized; repeated connection calls share one active transport. One handler per transport event dispatches to reference-counted subscribers; all handlers are removed on disconnect.
- Disconnect requests transport stop immediately, including during startup; queued cleanup completes before a later connection starts. Intentionally cancelled startup does not log a connection failure.
- Board GUIDs are compared case-insensitively across join, leave, and notification handling.
- Automatic reconnect attempts use delays of 0, 2, 10, and 30 seconds. Initial start failures require another `connect` call or hook remount.
- Successful reconnect rejoins the current board and emits a `reconnected` invalidation so consumers fetch changes missed offline.
- Reconciliation reloads board metadata, columns, statuses, and each column's tasks, including task versions and ordering. Column refreshes during reconciliation also reload the full workspace so they cannot leave resources stale. Board status follows the current date-based rules. Open task details refresh when no edit or mutation is in progress; unsaved editor drafts are preserved.
- Navigation during an in-flight join restores the latest requested board before reconciliation. Obsolete join results and access failures cannot restore or revoke a newer workspace. Delayed events and REST refresh results from a previous workspace are ignored.
- SignalR startup or transport failure does not disable REST CRUD or change the outcome of a successfully persisted REST mutation.
- Rejected re-subscription stops the connection and requests a REST reload. A revocation notice also disconnects the client and requests a REST reload.
- Recently received event IDs are deduplicated with a bounded 128-event cache. Consumers must still tolerate duplicates outside that cache by reloading state.

## Deployment and diagnostics

- The hub URL follows `VITE_API_BASE_URL`, including the existing `/api` prefix. The Vite `/api` proxy forwards WebSocket upgrades.
- Reverse proxies must forward WebSocket upgrades and allow long-lived requests. Multiple API instances require a shared SignalR backplane and a shared/reworked subscription registry; the current registry is process-local.
- Notifications and their queues are not persisted or replayed. Queue overflow, shutdown, restart, and outages can lose refresh hints. Use REST after reconnect; delivery is not guaranteed during outages.
- Application logs include connection IDs, board IDs, lifecycle events, rejected joins, revoked subscriptions, and failure types. Exception messages, tokens, and notification contents are omitted.
- Keep framework request logging below Information for hub requests, and redact `access_token` from reverse-proxy/access logs. Browser WebSocket/SSE URLs may carry the JWT.
- Frontend SignalR library logging is disabled because transport errors can include URLs; safe lifecycle diagnostics remain enabled.

## Validation

- Backend integration tests use the actual JSON hub protocol over TestServer WebSockets with PostgreSQL, covering JWT authentication, access rejection, board isolation, sender delivery, leave/disconnect cleanup, and credential revocation.
- Frontend tests cover connection serialization, board switching, event-handler cleanup, bounded duplicate handling, reconnect/rejoin behavior, and safe error diagnostics.
- Workflow tests cover persisted cross-column movement, same-column reordering, combined movement/reordering, status changes, board-scoped delivery, REST convergence across two connected sessions, and concurrent moves with the same task version. Failed persistence and validation do not publish. Frontend tests cover burst consolidation and older refresh results/errors completing after newer reads.
