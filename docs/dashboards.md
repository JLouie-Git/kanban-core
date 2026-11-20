# Dashboards

KanbanCore provides platform analytics for administrators and a personal work overview for every authenticated account. For setup and general security behavior, see the [Backend README](backend/README.md) and [Frontend README](frontend/README.md).

## Access and navigation

| Entry | Behavior |
|---|---|
| `/`, sign-in without a return URL, or the primary **Dashboard** link | Opens `/dashboard` for both regular users and administrators. |
| **Admin** link | Administrators open `/administration/dashboard`. |
| `/administration` | Redirects to `/administration/dashboard`. |
| Sign-in after requesting a protected route | Preserves that route, query parameters, and fragment. |

- Administrators can visit both dashboards using the primary navigation; there is no dashboard switcher.
- Unauthenticated dashboard navigation redirects to sign-in. Non-administrators requesting administration routes are redirected to `/projects` and do not see administrator navigation.
- Navigation uses React Router links and history without full-page reloads. API authorization is enforced independently of these route guards.

## Admin Dashboard

### Current statistics and card destinations

| Card / response field | Definition | Destination |
|---|---|---|
| Total Users / `totalUsers` | All existing accounts, including administrators. | `/administration/users` |
| Active Users / `activeUsers` | Accounts with `IsActive = true`. | `/administration/users?status=active` |
| Deactivated Users / `deactivatedUsers` | Accounts with `IsActive = false`. | `/administration/users?status=inactive` |
| Total Projects / `totalProjects` | All existing projects, across owners and memberships. | `/administration/projects` |
| Active Projects / `activeProjects` | Projects with `IsActive = true`. | `/administration/projects?status=active` |
| Inactive Projects / `inactiveProjects` | Projects with `IsActive = false`. | `/administration/projects?status=inactive` |

Statistics are calculated on each request. Project activation is independent of whether its tasks or boards are complete.

### Historical charts

- **User Registration History** counts existing accounts by their original creation date, including administrators and deactivated accounts.
- **Project Creation History** counts existing projects by their original creation date, across owners and activation states.
- Deactivation/reactivation does not create a new registration or project creation event. These charts aggregate existing records; they are not an immutable event log.
- Both charts default to **Current Year**, support the [date ranges](#date-ranges), and provide tooltips and a **View Data** drawer with a chronological table.
- Historical results use the [server-side cache](#caching-and-freshness); current statistics do not.

## User Dashboard

### Personal statistics and card actions

| Card / response field | Definition | Action |
|---|---|---|
| Total Projects / `totalProjects` | Projects with an active membership for the authenticated account, including inactive projects. | Opens `/projects`. |
| Owned Projects / `ownedProjects` | The subset of those projects currently owned by the account. | Opens `/projects?ownership=owned`. |
| Assigned Tasks / `assignedTasks` | Active tasks currently assigned to the account, on active boards in active projects with an active membership; includes every outcome. | Focuses and scrolls to **My Assigned Tasks**, selecting **All**. |
| Completed Tasks / `completedTasks` | Eligible assigned tasks whose current status outcome is `Completed`. | Focuses and scrolls to **My Assigned Tasks**, selecting **Completed**. |

These counts cover all eligible records, independently of preview limits. No matches produce zero counts.

### My Projects

- Returns up to **five** projects with an active membership, ordered by project `updatedAt` descending, then project ID ascending. Both active and inactive projects can qualify.
- Each row shows the project name, activation state, and current owner. Active projects include active-board and active-member counts; inactive projects omit both count fields.
- Changes to boards, columns, statuses, and tasks do not change the parent project's `updatedAt` or move it up this preview.
- Select a row by click, Enter, or Space to open `/projects/{projectId}`. Inactive projects use the permitted metadata-only overview.
- **View all** opens `/projects`. An empty preview offers the existing **Create Project** modal.

### My Assigned Tasks

- Returns at most **10** eligible assignments, ordered by required UTC `dueDate` ascending, `updatedAt` descending, then task ID ascending. Filtering and ordering precede the limit.
- Outcome filters use the task's current status:

| Filter | Matching status outcome |
|---|---|
| Unfinished (default) | `None` |
| Completed | `Completed` |
| Cancelled | `Cancelled` |
| Rejected | `Rejected` |
| All | Every outcome |

- The preview includes task, project, board, and status names. Only unfinished tasks due before today in UTC are marked **Overdue**.
- Select a row by click, Enter, or Space to open `/projects/{projectId}/boards/{boardId}?taskId={taskId}` and its task drawer.
- Refresh restores task selection from the URL. Back/Forward synchronizes the drawer with `taskId`; closing the drawer removes that parameter while retaining other query parameters.
- Temporary board-load failures preserve the requested task for retry. Invalid, missing, or inaccessible task links show a safe error without revealing restricted details.

### Project Progress

- Defaults to the most recently updated active project with an active membership. Selection is independent of the five-project preview.
- The searchable project picker uses case-insensitive server-side name search, pagination, and name/ID ordering. Inactive projects and inaccessible memberships are excluded.
- The default-selection workflow uses the existing update-sorted Projects list and checks project details for active membership. It may read further pages/details when newer projects belong to former memberships.
- A doughnut chart and accessible table show Unfinished, Completed, Cancelled, and Rejected counts and percentages of `totalTasks`. Counts include active tasks on active boards in the selected project, regardless of assignee.
- Zero eligible tasks produce a neutral chart and zero counts. **Refresh** reloads only the selected project's counts.
- Choosing a different project hides previous-project counts while loading. An inaccessible or inactive response clears the selection and asks the user to choose again.

### Task Completion Timeline

- Counts tasks currently assigned to the authenticated account whose current outcome is `Completed` and whose `FinishedAt` falls in the selected UTC range. Tasks, boards, projects, and membership must be active.
- Defaults to **Current Year** and supports the same [date ranges](#date-ranges), tooltips, and **View Data** table as the admin charts.
- **This is current-state reporting, not historical completion-event analytics.** Reassignment moves eligibility to the current assignee; reopening, cancellation, rejection, or deactivation removes a task from the completed counts. A later completion uses its current completion timestamp.
- It has no admin-history cache and no `calculatedAtUtc` response field.

## Date ranges

The optional `range` parameter applies to both admin historical endpoints and the personal completion timeline. Values are case-sensitive.

| API value / UI label | Periods returned | Grouping |
|---|---|---|
| `Last30Days` / Last 30 Days | Today and the preceding 29 UTC days. | Daily |
| `CurrentYear` / Current Year (default) | January through December of the current UTC year. Counts extend through the current UTC month; future months are zero. | Monthly |
| `Past5Years` / Past 5 Years | The current UTC calendar year and preceding four years. | Yearly |

- Date windows include their start and exclude their end. `periodStart` is the UTC day, first day of the month, or January 1 of the year.
- Periods are chronological and zero-filled, including empty datasets.
- An omitted `range` selects `CurrentYear`. Empty, unrecognized, or incorrectly cased values return HTTP 400.

## API contracts

All endpoints use `GET`. Requests require a valid bearer access token for an active account. Responses use camelCase JSON field names; GUIDs are strings, timestamps are UTC ISO 8601 strings, and `periodStart` is a `YYYY-MM-DD` date.

### Endpoints and parameters

| Endpoint | Parameters | Response |
|---|---|---|
| `/api/admin/users/statistics` | None | User statistics object. |
| `/api/admin/projects/statistics` | None | Project statistics object. |
| `/api/admin/users/registration-history` | Optional `range`. | Admin history object. |
| `/api/admin/projects/creation-history` | Optional `range`. | Admin history object. |
| `/api/me/dashboard/statistics` | None | Personal statistics object. |
| `/api/me/dashboard/projects` | None | Array of project previews; at most five. |
| `/api/me/dashboard/projects/lookup` | Optional `search`, `page` (default 1), `pageSize` (default 20; 1–100). | Paged project lookup. |
| `/api/me/dashboard/projects/{projectId}/outcomes` | Required project GUID in the route. | Project outcomes object. |
| `/api/me/dashboard/tasks` | Optional `outcome`: `Unfinished` (default), `Completed`, `Cancelled`, `Rejected`, `All`; case-insensitive. | Array of task previews; at most 10. |
| `/api/me/dashboard/tasks/completion-history` | Optional `range`. | Personal completion history object. |

- Lookup `search` matches a literal part of the project name, case-insensitively; blank search lists all eligible projects. Items sort by name, then project ID. Pages beyond the result return empty `items` while retaining the matching totals.
- `page` must be at least 1. Invalid pagination, a search containing a null character, or an empty/unrecognized `outcome` returns HTTP 400.
- Preview arrays return `[]` when empty; the lookup returns zero totals when no projects match.

### Response structures

The following shapes describe JSON fields, not additional API wrappers. Counts and pagination fields are integers.

| Response | Fields |
|---|---|
| User statistics | `totalUsers`, `activeUsers`, `deactivatedUsers`. |
| Project statistics | `totalProjects`, `activeProjects`, `inactiveProjects`. |
| Personal statistics | `totalProjects`, `ownedProjects`, `assignedTasks`, `completedTasks`. |
| Project preview item | `projectId`, `name`, `isActive`, `owner`, and, for active projects, `activeBoardCount`, `activeMemberCount`. `owner` contains `userId`, `displayName`, `userName`, `email`; owner label fields can be null. Descriptions and timestamps are not returned. |
| Paged project lookup | `items` (array of `{ projectId, name }`), `page`, `pageSize`, `totalCount`, `totalPages`. |
| Project outcomes | `unfinished`, `completed`, `cancelled`, `rejected`, `totalTasks` (the sum of the four outcome counts). |
| Task preview item | `taskId`, `projectId`, `boardId`, `statusId`, `title`, `projectName`, `boardName`, `statusName`, `outcome`, `dueDate`, `updatedAt`. `outcome` is a string: `None`, `Completed`, `Cancelled`, or `Rejected`. |
| Admin history | `range`, `calculatedAtUtc`, `periods` (array of `{ periodStart, count }`). |
| Personal completion history | `range`, `periods` (array of `{ periodStart, count }`); no calculation timestamp. |

`range` is returned as `Last30Days`, `CurrentYear`, or `Past5Years`. Inactive project previews omit count properties rather than returning null. Personal statistics and project outcomes return all count properties even when zero.

## Authorization and lifecycle restrictions

- Admin APIs check the account's **current active administrator status** on every request, before returning cached analytics. A stale administrator claim does not grant access after role revocation.
- Personal APIs derive identity from authentication. They accept no user-selection parameter; supplying another `userId` cannot retrieve that account's dashboard. Administrators use their own membership/assignment scope on personal APIs.
- Project statistics and previews require active membership. Ownership counts only within that set; project lookup accepts an active project's owner or an active member. Existing domain rules keep the current owner's membership active.
- Task statistics, task previews, completion timelines, and project outcomes exclude inactive tasks and boards. They also require an active project and current active membership.
- Inactive projects can remain in permitted project counts/previews, but those previews expose only project metadata and owner information, with no board/member counts or task details.
- Project deactivation ends non-owner memberships. Reactivating the project does not automatically reactivate those memberships; the owner retains membership. See the [backend lifecycle rules](backend/README.md) for the wider project/member workflow.
- Reassignment, ownership transfer, removal/rejoining, and supported entity deactivation/reactivation affect subsequent successful requests. Dashboards do not automatically stream lifecycle changes into their displayed data.

| Condition | API behavior |
|---|---|
| Missing/invalid/expired credentials or inactive account | HTTP 401. |
| Active non-administrator calling an admin API | HTTP 403. |
| Missing or inaccessible project outcomes resource | HTTP 404 with `{"error":"Project not found."}` for both. |
| Inactive project outcomes requested by an active member | HTTP 409 with `{"error":"Project is inactive."}`. A former member receives 404. |
| Empty project GUID for outcomes | HTTP 400; a malformed GUID does not match the route and returns 404. |

For general error and session handling, see the [Backend README](backend/README.md) and [Frontend README](frontend/README.md).

## Caching and freshness

- Only admin **registration history** and **project creation history** have a dashboard server-side cache: successful results are cached in memory for one hour per API instance, shared across authorized administrators.
- Cache keys distinguish the endpoint's response type, selected range, and effective UTC query window. A changed window uses a new key; cached responses retain their original `calculatedAtUtc`. Failed aggregations are not cached.
- Browser refresh and retry do not bypass that server cache. A cached historical chart can therefore lag current statistics until expiration or a window change.
- Admin statistics and personal dashboard APIs query current data on each request without this history cache.
- Admin statistics/history and personal project previews, lookup, outcomes, task previews, and completion history send `Cache-Control: no-store`. The personal statistics action does not explicitly set that header.

## Loading, errors, and retries

- Dashboard sections load independently. A failure does not block unrelated sections, and **Try again** retries only the failed request while preserving its filter/range.
- Loading indicators preserve controls, focus, and layout. Different task filters and project selections hide data belonging to the previous selection; charts retain previous-range data with its displayed-range label while the next range loads.
- Rapid filter, range, project, and search changes ignore superseded responses and errors. Independent retries do not reload other dashboard sections.
- Charts expose accessible tables through **View Data**; project progress includes a textual outcome table. Empty results show zero counts or a contextual empty state.
- Authentication failures use shared session handling. Permission errors use safe UI messages, and inaccessible project selections clear previously displayed restricted data.

## Implementation references

- [Frontend dashboard pages and API calls](../src/frontend/kanban-core-web/src/routes/pages/)
- [Personal dashboard controller](../src/backend/KanbanCore.Api/Controllers/MeController.cs) and [admin controllers](../src/backend/KanbanCore.Api/Controllers/)
- [Personal dashboard handlers and response records](../src/backend/KanbanCore.Application/Features/Me/)
- [Admin history caching](../src/backend/KanbanCore.Application/Features/Admin/Common/AdminHistoryCache.cs) and [UTC date windows](../src/backend/KanbanCore.Application/Common/History/HistoryDateWindow.cs)
- [Dashboard count queries](../src/backend/KanbanCore.Infrastructure/Repositories/DashboardStatisticsRepository.cs), [project queries](../src/backend/KanbanCore.Infrastructure/Repositories/ProjectRepository.cs), and [task queries](../src/backend/KanbanCore.Infrastructure/Repositories/TaskRepository.cs)
