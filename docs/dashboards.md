# Dashboards

The Admin Dashboard shows counts and creation trends for the whole application. The User Dashboard shows projects and tasks for the signed-in account. For setup, use the [Backend README](backend/README.md) and [Frontend README](frontend/README.md).

## Contents

- [Terms used in this guide](#terms-used-in-this-guide)
- [Access and navigation](#access-and-navigation)
- [Admin Dashboard](#admin-dashboard)
- [User Dashboard](#user-dashboard)
- [Date ranges](#date-ranges)
- [API contracts](#api-contracts)
- [Permissions and lifecycle changes](#permissions-and-lifecycle-changes)
- [Caching and freshness](#caching-and-freshness)
- [Loading, errors, and retries](#loading-errors-and-retries)
- [Troubleshooting](#troubleshooting)
- [Where to find the code](#where-to-find-the-code)

## Terms used in this guide

- **Active membership:** the account still belongs to the project. A removed member has an inactive membership, even if the project itself is active.
- **Active entity:** a project, board, or task that has not been deactivated. A completed task can still be active.
- **Task outcome:** the result assigned to a task's current status: `None`, `Completed`, `Cancelled`, or `Rejected`. The UI calls `None` **Unfinished**.
- **Preview:** a short list with a fixed maximum size. Dashboard totals can be larger than the number of preview rows.
- **UTC:** the timezone used to group chart dates and decide whether a task is overdue. It can differ from the browser's local timezone.

## Access and navigation

| Entry | Behavior |
|---|---|
| `/`, sign-in without a return URL, or the primary **Dashboard** link | Opens `/dashboard` for both regular users and administrators. |
| **Admin** link | Administrators open `/administration/dashboard`. |
| `/administration` | Redirects to `/administration/dashboard`. |
| Sign-in after requesting a protected route | Preserves that route, query parameters, and fragment. |

- Administrators can visit both dashboards using the primary navigation; there is no dashboard switcher.
- Unauthenticated dashboard navigation redirects to sign-in. Non-administrators requesting administration routes are redirected to `/projects` and do not see administrator navigation.
- Navigation uses React Router without full-page reloads. The backend also checks permissions on every API request, so a direct request cannot bypass the page's access rules.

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

Statistics are calculated on each request. **Active Projects** counts the project's activation flag, not whether its boards or tasks are complete.

### Historical charts

- **User Registration History** counts existing accounts by their original creation date, including administrators and deactivated accounts.
- **Project Creation History** counts existing projects by their original creation date, across owners and activation states.
- Deactivation and reactivation do not add another count. For example, reactivating a project created in January leaves its count in January. The charts group existing account and project records by creation date; they do not count activity-history events.
- Both charts default to **Current Year**, support the [date ranges](#date-ranges), and provide tooltips and a **View Data** drawer with a chronological table.
- Historical results use the [server-side cache](#caching-and-freshness); current statistics do not.

## User Dashboard

### Personal statistics and card actions

| Card / response field | Definition | Action |
|---|---|---|
| Total Projects / `totalProjects` | Projects with an active membership for the authenticated account, including inactive projects. | Opens `/projects`. |
| Owned Projects / `ownedProjects` | Projects counted in Total Projects that the account currently owns. | Opens `/projects?ownership=owned`. |
| Assigned Tasks / `assignedTasks` | Active tasks currently assigned to the account, on active boards in active projects with an active membership; includes every outcome. | Focuses and scrolls to **My Assigned Tasks**, selecting **All**. |
| Completed Tasks / `completedTasks` | Tasks counted in Assigned Tasks whose current status outcome is `Completed`. | Focuses and scrolls to **My Assigned Tasks**, selecting **Completed**. |

These counts cover every project or task that meets the rules above. They are not limited to the five project rows or 10 task rows shown in the previews. No matches produce zero counts.

### My Projects

- Returns up to **five** projects with an active membership, ordered by project `updatedAt` descending, then project ID ascending. Both active and inactive projects can qualify.
- Each row shows the project name, whether it is active, and its current owner. Active projects include counts of active boards and members; inactive projects omit both count fields.
- Changes to boards, columns, statuses, and tasks do not change the parent project's `updatedAt` or move it up this preview.
- Select a row by click, Enter, or Space to open `/projects/{projectId}`. An inactive project's overview shows project details but does not provide access to its boards or tasks.
- **View all** opens `/projects`. An empty preview offers the existing **Create Project** modal.

### My Assigned Tasks

- Shows at most **10** tasks assigned to the account. The task, board, project, and membership must all be active.
- The API first applies the outcome filter, then sorts by required UTC `dueDate` (earliest first), `updatedAt` (most recent first), and task ID (ascending). It returns the first 10 results.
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
- If the board request fails temporarily, retry keeps the task ID from the URL and opens the drawer after the board loads. Invalid, missing, or inaccessible tasks show an error instead of task details.

### Project Progress

- Selects the most recently updated active project where the account has an active membership. The selection can include a project outside the five-row preview.
- Typing in the project picker searches project names on the server, ignoring letter case. Results are paginated and sorted by name, then project ID. Projects that are inactive or unavailable to the account are excluded.
- To choose the default, the frontend makes one project-lookup request with `recentFirst=true` and `pageSize=1`. The database filters out inactive projects and former memberships before sorting, so no project-detail scan is needed. The picker continues to list projects by name.
- A doughnut chart and accessible table show Unfinished, Completed, Cancelled, and Rejected counts and percentages of `totalTasks`. Counts include active tasks on active boards in the selected project, regardless of assignee.
- If no tasks meet these rules, the chart shows an unfilled ring and zero counts. **Refresh** reloads only the selected project's counts.
- Choosing a different project hides previous-project counts while loading. An inaccessible or inactive response clears the selection and asks the user to choose again.

### Task Completion Timeline

- Counts tasks currently assigned to the authenticated account whose current outcome is `Completed` and whose `FinishedAt` falls in the selected UTC range. Tasks, boards, projects, and membership must be active.
- Defaults to **Current Year** and supports the same [date ranges](#date-ranges), tooltips, and **View Data** table as the admin charts.
- **The timeline describes tasks as they exist now.** If a completed task is reassigned from Alice to Ben, it stops counting for Alice and counts for Ben when both satisfy the membership rules. Reopening, cancellation, rejection, or deactivation removes it from completed counts. Completing it again uses the new completion date.
- Unlike the admin historical charts, the timeline queries current task data on each request. Its response does not include `calculatedAtUtc`.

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

Use this section when connecting a frontend section to the backend. All endpoints use `GET` and require a valid access token for an active account:

```http
Authorization: Bearer <access-token>
```

Responses use camelCase JSON field names. IDs are GUID strings, timestamps are UTC ISO 8601 strings, and `periodStart` is a `YYYY-MM-DD` date.

### Endpoints and parameters

| Endpoint | Parameters | Response |
|---|---|---|
| `/api/admin/users/statistics` | None | User statistics object. |
| `/api/admin/projects/statistics` | None | Project statistics object. |
| `/api/admin/users/registration-history` | Optional `range`. | Admin history object. |
| `/api/admin/projects/creation-history` | Optional `range`. | Admin history object. |
| `/api/me/dashboard/statistics` | None | Personal statistics object. |
| `/api/me/dashboard/projects` | None | Array of project previews; at most five. |
| `/api/me/dashboard/projects/lookup` | Optional `search`, `page` (default 1), `pageSize` (default 20; 1–100), `recentFirst` (boolean, default false). | Paged project lookup. |
| `/api/me/dashboard/projects/{projectId}/outcomes` | Required project GUID in the route. | Project outcomes object. |
| `/api/me/dashboard/tasks` | Optional `outcome`: `Unfinished` (default), `Completed`, `Cancelled`, `Rejected`, `All`; case-insensitive. | Array of task previews; at most 10. |
| `/api/me/dashboard/tasks/completion-history` | Optional `range`. | Personal completion history object. |

- Lookup `search` matches a literal part of the project name, case-insensitively; blank search lists all eligible projects. By default, items sort by name, then project ID. With `recentFirst=true`, they sort by `updatedAt` descending, then project ID ascending. Search and access rules apply before sorting and pagination. Pages beyond the result return empty `items` while retaining the matching totals.
- `page` must be at least 1. Omitting `recentFirst` or sending an empty value uses `false`. An invalid value such as `recentFirst=null` returns HTTP 400; the text `null` is not a boolean. Invalid pagination, a search containing a null character, or an empty/unrecognized `outcome` also returns HTTP 400.
- Preview arrays return `[]` when empty; the lookup returns zero totals when no projects match.

For example, this request returns the first 10 completed tasks after applying the assignment, membership, and active-state rules:

```http
GET /api/me/dashboard/tasks?outcome=completed
Authorization: Bearer <access-token>
```

### Response structures

Statistics, outcome counts, and chart endpoints return one JSON object. Project and task previews return arrays. Project lookup returns an object containing the result array and pagination information. Counts and pagination fields are integers.

| Response | Fields |
|---|---|
| User statistics | `totalUsers`, `activeUsers`, `deactivatedUsers`. |
| Project statistics | `totalProjects`, `activeProjects`, `inactiveProjects`. |
| Personal statistics | `totalProjects`, `ownedProjects`, `assignedTasks`, `completedTasks`. |
| Project preview item | `projectId`, `name`, `isActive`, `owner`, and, for active projects, `activeBoardCount`, `activeMemberCount`. `owner` contains `userId`, `displayName`, `userName`, `email`; the last three fields can be null. Descriptions and timestamps are not returned. |
| Paged project lookup | `items` (array of `{ projectId, name }`), `page`, `pageSize`, `totalCount`, `totalPages`. |
| Project outcomes | `unfinished`, `completed`, `cancelled`, `rejected`, `totalTasks` (the sum of the four outcome counts). |
| Task preview item | `taskId`, `projectId`, `boardId`, `statusId`, `title`, `projectName`, `boardName`, `statusName`, `outcome`, `dueDate`, `updatedAt`. `outcome` is a string: `None`, `Completed`, `Cancelled`, or `Rejected`. |
| Admin history | `range`, `calculatedAtUtc`, `periods` (array of `{ periodStart, count }`). |
| Personal completion history | `range`, `periods` (array of `{ periodStart, count }`); no calculation timestamp. |

`range` is returned as `Last30Days`, `CurrentYear`, or `Past5Years`. Inactive project previews omit count properties rather than returning null. Personal statistics and project outcomes return all count properties even when zero.

## Permissions and lifecycle changes

- Admin APIs check whether the account is still active and still an administrator before returning data, including cached charts. Removing the administrator role blocks the next admin request even if the access token still contains that role.
- Personal APIs read the account ID from the access token. They accept no user-selection parameter; adding another `userId` to the URL cannot retrieve that account's dashboard. An administrator's personal dashboard follows the same membership and assignment rules as a regular user's dashboard.
- Personal project counts and previews require active membership. Owned Projects counts only owned projects with that membership. Project lookup accepts an active project's owner or an active member. Domain rules keep the current owner's membership active.
- Task statistics, task previews, completion timelines, and project outcomes exclude inactive tasks and boards. They also require an active project and current active membership.
- Inactive projects can remain in project counts and previews when the account still has active membership. Their previews show the project ID, name, activation flag, and owner; they omit board/member counts and task details.
- Project deactivation ends non-owner memberships. Reactivating the project does not automatically reactivate those memberships; the owner retains membership. See the [backend lifecycle rules](backend/README.md) for the wider project/member workflow.
- After assignment changes, ownership transfer, membership changes, or entity activation changes, the next successful dashboard request uses the new state. An already open dashboard does not receive these changes automatically; the relevant section must fetch its data again.

| Condition | API behavior |
|---|---|
| Missing/invalid/expired credentials or inactive account | HTTP 401. |
| Active non-administrator calling an admin API | HTTP 403. |
| Missing or inaccessible project outcomes resource | HTTP 404 with `{"error":"Project not found."}` for both. |
| Inactive project outcomes requested by an active member | HTTP 409 with `{"error":"Project is inactive."}`. A former member receives 404. |
| Empty project GUID for outcomes | HTTP 400; a malformed GUID does not match the route and returns 404. |

For general error and session handling, see the [Backend README](backend/README.md) and [Frontend README](frontend/README.md).

## Caching and freshness

- The API keeps successful admin **registration history** and **project creation history** responses in memory for one hour. Other authorized administrators can receive the same saved response. Each running API process keeps its own cache.
- The saved response is identified by chart type, selected range, and the start/end dates used for the database query. A new date window uses a different cache entry. The response keeps its original `calculatedAtUtc`, which tells the client when those counts were calculated. Failed requests are not saved.
- Refreshing the browser or retrying can return the same saved response. For example, current statistics can show a newly created project before the cached creation chart includes it. The chart is recalculated after the entry expires or its date window changes.
- Admin statistics and personal dashboard APIs query current data on each request without this history cache.
- Admin statistics/history and personal project previews, lookup, outcomes, task previews, and completion history send `Cache-Control: no-store`. The personal statistics action does not explicitly set that header.

## Loading, errors, and retries

- Dashboard sections load separately. If My Projects fails, for example, personal statistics and task previews can still finish loading. **Try again** retries only the failed request and keeps its selected filter or range.
- Loading indicators keep controls, keyboard focus, and layout in place. Changing a task filter or project hides the previous selection's data. Admin historical charts and the completion timeline keep the previous chart and its range label visible while the next range loads.
- If an older request finishes after the user changes a filter, range, project, or search term, its response or error is ignored. Retrying one section does not reload the others.
- Charts expose accessible tables through **View Data**; project progress includes a textual outcome table. Empty results show zero counts or a contextual empty state.
- HTTP 401 responses use the application's shared sign-out handling. Permission errors show a message without displaying private server details. When access to the selected project is lost, its previously displayed counts are cleared.

## Troubleshooting

| What you see | What to check |
|---|---|
| Admin statistics changed, but a historical chart has not | Check `calculatedAtUtc`. The chart can use a saved response for up to one hour, while statistics are calculated on every request. |
| Completed Tasks differs from the completion timeline total | The card counts all currently completed assignments. The timeline also requires a `FinishedAt` inside the selected date range. |
| A task is missing from the assigned-task preview | Check the current assignee, outcome filter, active task/board/project state, and active membership. Only the first 10 sorted matches are shown. |
| A member's tasks are still missing after project reactivation | Project reactivation does not restore non-owner memberships. Check membership first, then the board and task activation states. |

## Where to find the code

| When changing or debugging | Start here |
|---|---|
| Which sections appear on each dashboard | [UserDashboardPage.tsx](../src/frontend/kanban-core-web/src/routes/pages/UserDashboardPage.tsx), [AdminDashboardPage.tsx](../src/frontend/kanban-core-web/src/routes/pages/AdminDashboardPage.tsx) |
| Personal dashboard requests and frontend response types | [userDashboardApi.ts](../src/frontend/kanban-core-web/src/routes/pages/userDashboardApi.ts) |
| Personal dashboard routes | [MeController.cs](../src/backend/KanbanCore.Api/Controllers/MeController.cs) |
| Admin statistics and chart routes | [AdminUsersController.cs](../src/backend/KanbanCore.Api/Controllers/AdminUsersController.cs), [AdminProjectsController.cs](../src/backend/KanbanCore.Api/Controllers/AdminProjectsController.cs) |
| Personal dashboard use cases and response records | [Application/Features/Me](../src/backend/KanbanCore.Application/Features/Me/) |
| Historical chart caching and UTC grouping | [AdminHistoryCache.cs](../src/backend/KanbanCore.Application/Features/Admin/Common/AdminHistoryCache.cs), [HistoryDateWindow.cs](../src/backend/KanbanCore.Application/Common/History/HistoryDateWindow.cs) |
| Personal statistics and project outcome queries | [DashboardStatisticsRepository.cs](../src/backend/KanbanCore.Infrastructure/Repositories/DashboardStatisticsRepository.cs) |
| Project previews and lookup queries | [ProjectRepository.cs](../src/backend/KanbanCore.Infrastructure/Repositories/ProjectRepository.cs) |
| Task previews and completion timeline queries | [TaskRepository.cs](../src/backend/KanbanCore.Infrastructure/Repositories/TaskRepository.cs) |
