# Kanban Core Frontend

The frontend is a React and TypeScript single-page application built with Vite. It provides authenticated project collaboration, Kanban board management, personal profile management, and administrator workflows over the Kanban Core API.

## Tech Stack

- React 19
- TypeScript 6
- React Router 7
- Vite 8
- Vitest and Testing Library
- ESLint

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
- The Kanban Core API running locally

Install dependencies and start the development server:

```powershell
cd src\frontend\kanban-core-web
npm install
npm run dev
```

Vite uses `http://localhost:5173` and requires that port to be available. In development it proxies `/api`, `/auth`, `/me`, and `/admin` to `http://localhost:5102`.

## API Configuration

API requests use same-origin paths by default. For a separately hosted API, set `VITE_API_BASE_URL` before building. The value must include the `/api` suffix because the API helper derives the sibling `/auth`, `/me`, and `/admin` roots from it.

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com/api'
npm run build
```

Cross-origin deployments must also configure the backend CORS allowlist and HTTPS correctly because refresh authentication uses a secure, HTTP-only cookie.

## Application Routes

| Route | Access | Purpose |
|---|---|---|
| `/login` | Public | Sign in with username or email and password. |
| `/register` | Public | Create an account and authenticated session. |
| `/profile` | Authenticated | View and edit the current profile or change password. |
| `/projects` | Authenticated | List owned and joined projects and create a project. |
| `/projects/:projectId` | Authenticated | View an accessible project and its boards. |
| `/projects/:projectId/edit` | Project owner | Edit, deactivate, reactivate, or transfer the project. |
| `/projects/:projectId/members` | Project owner/member | View members; active owners can add, remove, or reactivate them. |
| `/projects/:projectId/boards/:boardId` | Active project owner/member | Use the Kanban board workspace. |
| `/administration/users` | Administrator | Search, filter, inspect, deactivate, and reactivate users. |
| `/administration/projects` | Administrator | Search and filter projects. |
| `/administration/projects/:projectId` | Administrator | Inspect a project, its members, and transfer ownership. |

The root route redirects authenticated users to `/profile`. `/administration` redirects to its users page, and unmatched routes show the not-found page. Authentication is enforced by `AuthenticatedLayout`; administrator pages additionally validate the admin role.

## Product Workflows

### Projects And Membership

- Users can create projects and see projects they own or have joined.
- Project pages expose details, boards, and membership navigation.
- Owners can edit project metadata, deactivate or reactivate a project, transfer ownership, and manage members.
- Member selection uses paginated lookup results and supports bulk-add outcomes from the API.
- Inactive projects and memberships restrict actions in the UI, while the API remains the authorization authority.

### Board Workspace

- Project owners can create, edit, deactivate, and reactivate boards.
- Owners can create, rename, reorder, activate, deactivate, and delete columns, and manage statuses.
- Active project members can create, view, update, move, activate, deactivate, and delete tasks.
- Task details are displayed in a drawer; create and edit actions use focused forms and dialogs.
- Drag-and-drop task movement preserves the latest server version and recovers from stale or failed moves by reloading authoritative board state.

### Administration

- Administrators can browse paginated users and projects with search and active-state filters.
- User details are shown without leaving the list workflow.
- Deactivating a user accounts for owned active projects; ownership can be transferred through the project administration workflow.
- Project details include members and ownership-transfer controls.

## Authentication And Session Lifecycle

- JWT access tokens are kept in memory and attached to authenticated API requests.
- Refresh tokens remain in HTTP-only cookies and are never read by frontend code.
- The app restores a session through `POST /auth/refresh`, then loads the current profile from `GET /me`.
- Scheduled refreshes run before access-token expiry. Definitive `401` or `403` responses clear the local session. Other failures retry indefinitely with exponential backoff capped at five minutes, stopping when refresh succeeds or the current session is replaced or cleared.
- Login, registration, refresh, and logout serialize refresh-cookie mutations with the Web Locks API when available.
- Authentication generations prevent late login, registration, refresh, or profile responses from restoring an older session.

### Cross-Tab Behavior

All tabs share the origin-wide refresh cookie, although each tab keeps its own in-memory access token.

- Password changes broadcast a local sign-out through `BroadcastChannel`, with a `localStorage` event fallback.
- Logout cleanup finishes before a queued login or registration can replace the cookie.
- If refresh returns a JWT for a different subject, the previous profile is cleared and `/me` loads the new account before associating profile data with the session.
- Slow profile responses are ignored when their authentication generation is no longer current.

This prevents the interface from displaying one user while API calls execute with another user's permissions.

## API And State Handling

- `src/lib/api.ts` centralizes base-URL construction, bearer headers, JSON parsing, and typed API errors. Cookie-bearing authentication requests are handled by the auth API module.
- Feature API modules define frontend contracts alongside their requests. These types must remain aligned with backend DTOs.
- Shared request helpers provide loading, error, empty, retry, pagination, and debounced-search behavior.
- A `401` response triggers the centralized unauthorized flow instead of allowing individual pages to retain stale authentication state.
- Mutation requests send entity `version` values required by backend optimistic concurrency checks.
- A concurrency-related `409 Conflict` indicates stale data; affected workflows block unsafe follow-up edits or reload authoritative server state. Other `409` responses represent business conflicts, such as duplicate names or inactive resources, and are handled according to the server message and workflow.

## UI Conventions

- Page-level routes own data loading and workflow state.
- Shared state components provide consistent loading, empty, error, and retry experiences.
- Modals are used for focused create, confirmation, and conflict workflows; drawers preserve context for details.
- Destructive and state-changing actions expose disabled, pending, success, and failure states.
- Forms provide client-side validation, accessible labels, field errors, and server-error feedback.
- Layout and controls are responsive and keyboard-accessible; icon-only actions require accessible names.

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

Tests cover routing, authentication races and cross-tab behavior, API contracts, project and administration workflows, board interactions, concurrency recovery, validation, and accessible UI states. Add or update tests in the external frontend test workspace when behavior changes.

## Production Notes

- Build-time environment values are embedded into the Vite bundle; set `VITE_API_BASE_URL` before `npm run build`.
- Same-origin hosting is the simplest deployment because the application depends on a secure refresh cookie.
- A separately hosted API must allow the exact frontend origin and credentials.
- The host must serve `index.html` as the fallback for client-side routes.
- Run tests, lint, type-checking, and the production build before deployment.
