# Kanban Core Frontend

The frontend is a React and TypeScript single-page application built with Vite.

- Provides authenticated project collaboration and Kanban board management.
- Supports personal profile management and administrator workflows.
- Edit Profile changes username, display name, and phone number. The separate Change email action in the profile rail requires the current password; changed addresses start unverified and can be verified from Account Settings.
- Uses the Kanban Core API.
- Synchronizes committed column, status, and task workflow changes across sessions viewing the same board through SignalR notifications and REST workspace reloads. Reconnection restores the currently viewed board and reloads its metadata, columns, statuses, and tasks. REST CRUD remains available during SignalR outages. Rapid task hints share a refresh; stale events and responses cannot affect a newly viewed board. See [board real-time infrastructure](../backend/realtime.md) for the event contract, reconnect behavior, and delivery limits.

## Tech Stack

- React 19
- TypeScript 6
- React Router 7
- Vite 8
- Vitest and Testing Library
- ESLint

## Activity History

- Project page, board drawer, and task drawer action rails open a shared Activity History modal, including for read-only users with access to the resource.
- Project history is available to owners, including on inactive projects, and active members of active projects. Inactive members can view the project overview but do not see the history action.
- Project history includes descendant activity; board history includes its Column, Status, and Task activity. Task history uses the task-scoped API.
- The Account page action rail opens the signed-in user's history. System administrators can open a managed account's history from its user details drawer, including for inactive accounts. Account history uses account-only events and event filter options.
- Account activity shows recorded Before and After values for changes such as display name. Password changes show event metadata, and account activation and deactivation show the responsible actor.
- History loads fresh on every open, newest first. Load more retrieves older records using the API cursor while preserving visible entries. Pagination failures change the same button to Retry, retaining focus; pending requests block repeated activation.
- Combine actor, event type, and date filters with Apply. Selections remain pending until applied; Apply and Clear restart pagination in the current resource scope. Load more retains the applied filters.
- Type in Event type to search its options, then select a matching event. Search text narrows the dropdown only; Apply sends the selected event to the activity API.
- Actor suggestions come from loaded history and use stable user IDs; enter another actor ID to include actors outside those suggestions, or choose `system` for system activity. Filtering and pagination run on the backend without total-count requests.
- Date bounds use compact combined date-time fields. Each opens a date and time popup with hours `1`–`12`, separate AM/PM selection, and minutes limited to `00` and `30`. Selections convert from local time to UTC. If needed, start rounds down and end rounds up to the API's half-hour boundaries; an adjustment notice shows the effective local range. Already aligned bounds remain unchanged. Invalid dates and ranges where start is not earlier than end are rejected before rounding. Start is inclusive, end is exclusive, and an omitted end includes the latest activity.
- Existing rows and expanded details remain visible while requests are pending or fail. Empty filtered results have a dedicated message; late responses after filter changes or closure are ignored.
- Activities appear in an Actor / Activity / Action / Date table within a large modal; click a row to expand its details. All changed fields in that record share one Before panel and one After panel, with field names inside each panel. Panels appear side by side on larger screens and stack on smaller screens. Separate records remain separate; no operation grouping is inferred.
- Actors and affected members use current names returned by the API, falling back from display name to username to email. Membership activity rows show the affected user's resolved name instead of their recorded ID. System and missing accounts retain System and Deleted User labels. Field values and labels retain their historical content and display as safe plain text. Timestamps use the browser's local timezone.
- History has no live updates, polling, or background refresh.

## Markdown Content

- Task comments and project, board, and task descriptions share a Markdown editor with Write/Preview tabs and a formatting toolbar. Toolbar actions format selected text or insert Markdown at the cursor.
- Block formatting applies to complete lines. The editor manages undo/redo for typing, paste, and toolbar changes through Undo/Redo buttons and Ctrl/Cmd+Z, Ctrl/Cmd+Shift+Z, or Ctrl+Y. History retains up to 100 edit steps for the active editing session and resets when an external update replaces the draft. Browser-native Undo menus may not reflect editor-managed history.
- Supports headings, bold, italic, ordered and unordered lists, links, inline and fenced code, Unicode emojis, and symbols. Single line breaks remain visible.
- Content is stored as text and remains editable. Markdown syntax is interpreted when displayed.
- Raw HTML is displayed as text. Links allow HTTP, HTTPS, mailto, and relative destinations; unsafe schemes are blocked. Markdown links open in a new tab. Embedded images and interactive checklists are unavailable.
- Compact project cards and draft conflict comparisons show source text; detail views render Markdown.

## Workspace Structure

```text
src/frontend/kanban-core-web/
  public/       Static assets
  src/
    admin/      Administrator API clients and contracts
    app/        Application shell and app-level styles
    auth/       Authentication state, API calls, roles, and session coordination
    boards/     Board API clients, forms, workspace loading, and recovery helpers
    components/ Shared UI and project creation components
    lib/        API, environment, pagination, request-state, and utility helpers
    projects/   Project and membership API clients and components
    routes/     Route definitions, layouts, and page components
    styles/     Global styles and design tokens

tests/frontend/kanban-core-web/
  unit/         Vitest and Testing Library coverage
  vitest.config.ts
```

## Development Setup

### Prerequisites

- Node.js compatible with the versions required by Vite 8
- npm
- .NET SDK to export the local HTTPS development certificate
- The Kanban Core API running locally

1. Start the API using the [backend setup instructions](../backend/README.md#setup-instructions).
2. Open the frontend workspace:

   ```powershell
   cd src\frontend\kanban-core-web
   ```

3. Install dependencies:

   ```powershell
   npm install
   ```

4. Trust and export the .NET development certificate for Vite:

   ```powershell
   dotnet dev-certs https --trust
   New-Item -ItemType Directory -Force .certs
   dotnet dev-certs https --export-path .certs/localhost.pem --format PEM --no-password
   ```

   The certificate and private key remain in the Git-ignored `.certs` directory, which Vite blocks from HTTP access. Repeat the export when the development certificate expires or is replaced.

5. Start the development server:

   ```powershell
   npm run dev
   ```

- Vite uses `https://localhost:5173`; that port must be available. Use `localhost` consistently for both frontend and API URLs.
- HTTPS keeps registration and refresh cookies same-site when the API uses `https://localhost:7195/api`, including in private browsing. The backend HTTPS launch profile supplies that endpoint, and the development CORS allowlist includes the frontend HTTPS origin.
- Development proxies `/api` to `http://localhost:5102`.

## API Configuration

- API requests use same-origin paths by default.
- For a separately hosted API, set `VITE_API_BASE_URL` before building.
- Include the `/api` suffix in that URL.
- All API clients use this base URL, including authentication, account settings, and administration.

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com/api'
npm run build
```

- Cross-origin deployments must configure the backend CORS allowlist and HTTPS.
- Refresh authentication uses a secure, HTTP-only cookie.

### Cookies and Browser Storage

- A notice in the shared application layout explains cookie and browser-storage use on every page.
- Registration cookies bind email verification to the browser that started registration. They expire automatically, and successful account creation clears the current attempt's cookie.
- The refresh-token cookie maintains sign-in across access-token expiry and page reloads. Signing out clears it.
- Both cookie types use `Secure` and `HttpOnly`; frontend code cannot read their values.
- The application currently sets no optional, analytics, or advertising cookies.
- Local storage remembers the light/dark theme preference and coordinates sign-in changes and password-change sign-out across tabs. These entries are not cookies and do not contain access or refresh tokens.

## Application Routes

| Route | Access | Purpose |
|---|---|---|
| `/login` | Public | Sign in with username or email and password. |
| `/register` | Public | Verify email with an OTP, create an account, then sign in. |
| `/forgot-password` | Public | Request a password reset email for a verified account. |
| `/reset-password` | Public | Choose a new password using the recovery link. |
| `/profile` | Authenticated | View and edit the current profile or change password. |
| `/dashboard` | Authenticated | View personal statistics, up to five recently updated projects, up to 10 assigned tasks by outcome, and selected-project progress. |
| `/projects` | Authenticated | List owned and joined projects and create a project. Add `?ownership=owned` to show owned projects only. |
| `/projects/:projectId` | Authenticated | View an accessible project and its boards. |
| `/projects/:projectId/edit` | Project owner | Edit, deactivate, reactivate, or transfer the project. |
| `/projects/:projectId/members` | Project owner/member | View members; active owners can add, remove, or reactivate them. |
| `/projects/:projectId/boards/:boardId` | Active project owner/member | Use the Kanban board workspace. |
| `/administration/dashboard` | Administrator | View current counts for all users (including administrators) and all projects. User cards show total, active, and deactivated accounts. Project cards show total, active, and inactive projects based on `IsActive`. Each card opens the matching management view. |
| `/administration/users` | Administrator | Search, filter, inspect, deactivate, and reactivate users. |
| `/administration/projects` | Administrator | Search and filter projects. |
| `/administration/projects/:projectId` | Administrator | Inspect a project, its members, and transfer ownership. |

- The forgot-password page offers administrator assistance when self-service recovery is unavailable. This guidance is shown to everyone without revealing account or email verification status.
- The root route and sign-in without a requested destination open the User Dashboard for all authenticated users. Sign-in preserves an explicitly requested route, including its query parameters and fragment.
- The primary **Dashboard** link opens the User Dashboard for all authenticated users.
- **Total Projects** and **Owned Projects** open the corresponding Projects list. **Assigned Tasks** and **Completed Tasks** jump to **My Assigned Tasks** and select **All** or **Completed**. The preview starts on **Unfinished**.
- **My Projects** shows up to five active and inactive projects in a compact table, preserving the preview API's most recently updated order. Select a project row (click, Enter, or Space) to open the existing project overview; inactive rows show project metadata without board or member counts. Active counts appear only when supplied by the API. **View all** opens `/projects`; an empty preview offers authenticated users the existing **Create Project** workflow.
- **My Assigned Tasks** shows up to ten eligible assigned tasks in API order: due date ascending (missing dates last), then most recently updated, then task ID. Filters select Unfinished (default), Completed, Cancelled, Rejected, or All. Skeleton rows and a compact loading spinner appear while a different filter loads; results from the previous filter are hidden. Only unfinished tasks with a due date before today (UTC) show **Overdue**.
- Select an assigned task row (click, Enter, or Space) to open the board task drawer using `/projects/{projectId}/boards/{boardId}?taskId={taskId}`. Refresh restores the drawer; closing it removes `taskId` without reloading the board. Temporary board-load failures preserve the requested task so retry restores the drawer. Unavailable task links display an error through the existing authorized task-details flow, and the drawer can be closed to continue using the board.
- **Project Progress** defaults to the most recently updated active project with an active membership. Its searchable dropdown uses server-side project-name search and pagination across accessible active projects, independently of the five-project preview. A doughnut chart and accessible table show Unfinished, Completed, Cancelled, and Rejected counts and percentages using the API's total eligible tasks (active tasks on active boards, regardless of assignee). Zero-task projects show a neutral ring and zero counts. A chart skeleton appears while a new selection loads; options from a previous search are hidden. **Refresh** retains the selected project's chart while reloading its statistics; an inactive or inaccessible response clears the selection and asks the user to choose again.
- **Task Completion Timeline** charts the API's currently completed tasks assigned to the authenticated user, by UTC completion date. It defaults to **Current Year** (monthly), with **Last 30 Days** (daily) and **Past 5 Years** (yearly) options. Zero-count periods remain visible; tooltips show each period and count, and **View Data** opens an accessible table. Reassigned tasks count toward their current assignee; reopened, cancelled, rejected, and inactive tasks and tasks in inactive projects or boards are excluded. This represents current state rather than historical completion events.
- Personal Statistics, My Projects, My Assigned Tasks, Project Progress, and Task Completion Timeline load independently. **Try again** reloads only the failed request; project search, pagination, and timeline range changes do not refresh other dashboard sections. The timeline preserves its previous chart and displayed-range label during loading and recoverable errors, and ignores stale responses.
- The **Admin** link opens the Admin Dashboard. `/administration` redirects to the Admin Dashboard as well.
- **User Registration History** charts UTC registration counts for all accounts, including deactivated accounts. It defaults to monthly counts for the current year. Administrators can also select daily counts for the last 30 days or yearly counts for the past five years. **View Data** opens a drawer with the displayed range and a table that includes zero-count periods.
- **Project Creation History** charts UTC creation counts for existing projects across all owners and activation states. It offers the same date ranges, defaults to the current year, and updates independently of the other dashboard sections. **View Data** opens a drawer with the displayed range and a table that includes zero-count periods.
- Each Admin Dashboard section loads independently. **Try again** reloads only the failed section using its selected range, where applicable. A chart keeps its previous result labeled with the displayed range while loading a different range.
- Unmatched routes show the not-found page.
- Protected routes require authentication; administrator pages also require the admin role.

## Product Workflows

### Projects And Membership

- Users can create projects and see projects they own or have joined.
- The Projects toolbar combines server-side name, owner, or description search with separate **Status** (All projects, Active, Inactive) and **Project ownership** (All projects, Owned projects) filters. Filters combine, reset pagination to page one, and remain in the URL. Controls and result placeholders stay in place while requests are pending; retries use the current search and filters.
- Project pages expose details, boards, and membership navigation.
- Owners can edit project metadata, deactivate or reactivate a project, transfer ownership, and manage members.
- Member selection uses paginated lookup results and supports bulk-add outcomes from the API.
- Inactive projects and memberships restrict actions in the UI, while the API remains the authorization authority.

### Board Workspace

- Project owners can create, edit, deactivate, and reactivate boards.
- Owners can create, rename, reorder, activate, deactivate, and delete columns, and manage statuses.
- Status create/edit forms let owners choose **None**, **Completed**, **Cancelled**, or **Rejected**; several statuses may share an outcome.
- Terminal task cards show their distinct outcome in place of overdue indicators. The details drawer retains the original due date and displays **Finished at** in the user's local timezone.
- Boards with at least one active task and all active tasks in terminal outcomes display **Finished** instead of overdue state. The board drawer retains the original end date and shows **Finished at** in the user's local timezone. If changes to active tasks or their statuses reopen the board, its finished date is cleared and hidden, and its status is recalculated from its start and end dates.
- Reopening a task restores normal due-date evaluation. Outcome changes refresh task cards, open details, and board state while preserving open task edit drafts.
- Status conflict recovery also refreshes outcome views when it discovers a changed outcome. If that refresh fails, status changes remain blocked until **Refresh statuses** succeeds.
- Task conflict recovery and manual column refreshes reload board state alongside task cards so outcome and finished badges reflect the latest task state.
- Active project members can create, view, update, move, activate, deactivate, and delete tasks.
- Permanent deletion requires an inactive task with no comments or replies. The confirmation explains this restriction, and blocked deletion displays the server's error. Deactivation and reactivation preserve discussions.
- Task details are displayed in a drawer; create and edit actions use focused forms and dialogs.
- The task drawer includes Markdown comments and one-level replies. Owners and active members can post on active tasks in active boards and projects. Replies appear in an indented thread with connecting lines beneath their parent. The Reply to comment action opens a composer inside that thread; its draft survives collapsed threads, background refreshes, and failed submissions. Finish or cancel the current reply before choosing another thread.
- Authors can edit their comments inline and delete comments after confirmation; comments with replies cannot be deleted. Collapsing a thread with an active edit moves the editor outside the hidden thread so its draft and Save/Cancel controls remain accessible. Modified comments show `(edited)`. View history loads previous versions on demand, newest first, with editor identity and replacement time.
- Comment and reply creation, edits, and deletions synchronize through the existing board connection while that task is viewed. Reconnection refreshes its comments through REST. Loaded pages and expanded threads remain open, unsaved drafts are preserved, and changed or deleted comments show conflict controls without automatically replacing edits. Comment hints do not refresh task details or trigger task-edit conflicts. Failed synchronization preserves visible comments and drafts and offers a retry.
- Comments initially load 20 at a time. Expand a thread to retrieve replies, and use Load More for additional comments or replies. Collapsing keeps loaded replies, pagination, and drafts mounted; reopening shows them immediately while refreshing in the background. Loaded replies also stay visible when newly posted parent comments refresh into the discussion. The compact toggle indicates the first load without briefly displaying a loading panel. Successful posts clear the form and appear immediately; failed submissions preserve the draft.
- Comments and revisions show the current display name, falling back to username, with an initials avatar placeholder. Profile pictures are not currently stored. Timestamps use relative labels that refresh every minute; hover for the complete local date and time.
- Consecutive comments by the same author less than one minute apart stack beneath a single avatar and name, including across loaded pages. Each comment keeps its own content, timestamp tooltip, and history/reply actions.
- Unsent comments and pending posts survive temporary failures during background task and workspace refreshes. Submission stays disabled until the workspace recovers; confirmed access loss still closes the drawer. Successful posts appear immediately even when older discussion pages remain unloaded, and are deduplicated as those pages load.
- Long task descriptions have **See more** and **See less** controls in the drawer and update review.
- Drag-and-drop task movement preserves the latest server version and recovers from stale or failed moves by reloading authoritative board state.

### Task Drafts And Update Review

- Task edit drafts stay in the active editing session during realtime updates, stale saves, and failed requests.
- Closing, cancelling, signing out, or navigating away from an editor with unsaved changes asks before discarding them, including browser Back navigation.
- A newer task version blocks saving until **Review updates** fetches that task and compares the original, draft, and server values. Only changed fields appear; outcome, finished time, and other server-controlled fields are read-only.
- Every review requires confirmation. User-only changes remain in the draft, server-only changes use the server value, identical changes agree automatically, and different changes to the same field require a choice.
- Confirming a review updates the editing baseline and concurrency version without saving. Another detected update requires another review.
- Deleted, inactive, or inaccessible tasks preserve the draft and block unsafe saves.

### Administration

- Administrators can browse paginated users and projects with search and active-state filters.
- User details are shown without leaving the list workflow.
- Deactivating a user accounts for owned active projects; ownership can be transferred through the project administration workflow.
- Project details include members and ownership-transfer controls.

## Authentication And Session Lifecycle

- JWT access tokens are kept in memory and attached to authenticated API requests.
- Refresh tokens remain in HTTP-only cookies and are never read by frontend code.
- The app restores a session through `POST /api/auth/refresh`, then loads the current profile from `GET /api/me`.
- Scheduled refreshes run before access-token expiry.
- Definitive `401` or `403` refresh responses clear the local session.
- Other refresh failures retry indefinitely with exponential backoff.
- The retry delay is capped at five minutes.
- Retries stop when refresh succeeds or the current session is replaced or cleared.
- Login, refresh, and logout serialize refresh-cookie mutations with the Web Locks API when available.
- Authentication generations prevent late login, refresh, or profile responses from restoring an older session.

### Cross-Tab Behavior

All tabs share the origin-wide refresh cookie, although each tab keeps its own in-memory access token.

- Password changes broadcast a local sign-out through `BroadcastChannel`, with a `localStorage` event fallback.
- Successful password resets clear the original browser session and broadcast sign-out for sessions established before the reset request. A newer login in any tab is preserved using a shared login revision in browser storage. The confirmation page remains visible; Return to sign in opens the login form.
- Logout cleanup finishes before a queued login can replace the cookie.
- If refresh returns a JWT for a different subject, the previous profile is cleared.
- `/api/me` loads the new account before its profile is associated with the session.
- Slow profile responses are ignored when their authentication generation is no longer current.

This prevents the interface from displaying one user while API calls execute with another user's permissions.

## API And State Handling

- Shared API helpers centralize base URLs, bearer headers, JSON parsing, and typed errors.
- The auth API module handles cookie-bearing authentication requests.
- Feature API modules define frontend contracts alongside their requests.
- These types must remain aligned with backend DTOs.
- Shared request helpers provide loading, error, empty, retry, pagination, and debounced-search behavior.
- A `401` response triggers the centralized unauthorized flow instead of allowing individual pages to retain stale authentication state.
- Mutation requests send entity `version` values required by backend optimistic concurrency checks.
- A concurrency-related `409 Conflict` indicates stale data.
- Affected workflows block unsafe edits or reload authoritative server state.
- Other `409` responses indicate business conflicts, such as duplicate names or inactive resources.
- These conflicts follow the server message and the affected workflow.

## UI Conventions

- Page-level routes own data loading and workflow state.
- Most page code loads on demand. Navigation keeps the current page visible while the next page's code downloads; an initial visit shows a loading indicator, and failed page downloads offer a reload action. Password recovery and email verification remain eagerly loaded so URL credentials are cleared immediately.
- Shared state components provide consistent loading, empty, error, and retry experiences.
- Inline loading uses compact spinner slots beside the relevant heading or within the existing drawer, list, or picker. Loading messages remain available to screen readers without crowding filter labels. Slots stay mounted while idle to preserve layout; spinners respect reduced-motion preferences. Initial loading panels retain their contextual titles and descriptions.
- Modals are used for focused create, confirmation, and conflict workflows; drawers preserve context for details. Outside clicks do not dismiss drawers. Use Escape or the Return action at the bottom of the drawer rail; pending operations and unsaved-draft safeguards still apply. Project previews expose View Details through their action rail.
- Destructive and state-changing actions expose disabled, pending, success, and failure states.
- Forms provide client-side validation, accessible labels, field errors, and server-error feedback.
- The desktop layout supports browser viewports of 1024 × 720 CSS pixels and larger.
- Layout and controls are responsive and keyboard-accessible. Icon-only actions require accessible names.

## Scripts And Validation

Run commands from `src/frontend/kanban-core-web`:

```powershell
npm test
npm run lint
npm run typecheck
npm run build
```

| Command | Purpose |
|---|---|
| `npm run dev` | Start the Vite development server. |
| `npm test` | Run the Vitest suite in `tests/frontend/kanban-core-web`. |
| `npm run lint` | Run ESLint across the frontend workspace. |
| `npm run typecheck` | Validate the TypeScript project without producing a deployment bundle. |
| `npm run build` | Type-check and create the production bundle in `dist`. |
| `npm run preview` | Serve the production bundle locally for final verification. |

Tests cover:

- Routing, authentication races, and cross-tab behavior.
- API contracts, project workflows, and administration.
- Board interactions and concurrency recovery.
- Validation and accessible UI states.

Update tests in the external frontend test workspace when behavior changes.

## Known Limitations

- Session expiry and other forced sign-outs clear authentication immediately, without waiting for unsaved-draft confirmation.
- Field-by-field update review applies only to tasks. Project, board, column, and status conflicts use reload-based recovery.

## Production Notes

- Build-time environment values are embedded into the Vite bundle; set `VITE_API_BASE_URL` before `npm run build`.
- Same-origin hosting is the simplest deployment because the application depends on a secure refresh cookie.
- A separately hosted API must allow the exact frontend origin and credentials.
- The host must serve `index.html` as the fallback for client-side routes.
- Run tests, lint, type-checking, and the production build before deployment.

## Troubleshooting

| Symptom | Check or action |
| --- | --- |
| Vite reports that port 5173 is in use | Stop the process occupying that port. The configured `strictPort` prevents automatic port changes. |
| Development requests fail with a proxy connection error | Start the API on `http://localhost:5102` and confirm it is reachable. |
| Deployed requests use the wrong API URL | Set `VITE_API_BASE_URL` with the `/api` suffix, then rebuild and redeploy. |
| Browser reports a CORS error | Allow the exact frontend origin and credentials in backend CORS settings. |
| Login succeeds but session restoration fails | Check whether the browser accepts and sends the refresh cookie. Verify HTTPS, origin, and cookie path settings. |
| A direct link to a client-side route returns 404 | Configure the host to serve `index.html` as the route fallback. |
| An update returns a concurrency-related `409` | Reload authoritative data before retrying the change. |

- Do not include tokens, cookies, or authorization headers in diagnostic reports.

### Registration

- `/register` asks for email first, then a six-digit verification code. Username and password fields appear only after the server accepts the code for the current registration cookie.
- Resend becomes available when the current OTP expires. The server enforces the resend limit, attempt count, and all deadlines.
- Resend feedback is conditional: a successful HTTP response does not prove delivery or account eligibility. Start again or try signing in if no code arrives; the response's retry window does not extend the actual server-side session.
- Successful account creation redirects to `/login`; registration never stores an access token or signs the user in.
- Attempt IDs stay in page memory and session secrets stay in secure HttpOnly cookies. Reloading the page starts a new flow; use Start again when a session expires.
- Resend remains disabled until the current code expires, including after a wrong code. Expired registration attempts disable verification and resend and direct the user to Start again. Failed operations clear earlier success notices.
- Account creation shows validation and expiration messages from the API. Conflicts suggest another username or signing in with an existing account; server and network failures show generic retry guidance.
- Local email is captured by Mailpit at [http://localhost:8025](http://localhost:8025); run Docker Compose and the API HTTPS profile.
