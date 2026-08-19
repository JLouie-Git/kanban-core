# Kanban Core Frontend

React and TypeScript frontend for Kanban Core, built with Vite. The complete frontend guide covers setup, routes, product workflows, authentication, UI conventions, testing, and deployment in [`docs/frontend/README.md`](../../../docs/frontend/README.md).

## Development

```powershell
cd src\frontend\kanban-core-web
npm install
npm run dev
```

The dev server starts at the local URL printed by Vite, usually
`http://localhost:5173/`.

API requests use the same origin by default through `/api`, `/auth`, `/me`, and
`/admin`. The Vite development server proxies those paths to the local backend
at `http://localhost:5102`.

For a deployment where the API is hosted on a different origin, set
`VITE_API_BASE_URL` to the API base URL before building. The value should include
the `/api` suffix, for example:

```powershell
$env:VITE_API_BASE_URL = 'https://api.example.com/api'
npm run build
```

## Scripts

- `npm run dev` starts the local Vite development server.
- `npm run build` type-checks and creates a production build.
- `npm run preview` serves the production build locally.
- `npm run lint` runs ESLint.
- `npm run typecheck` runs the TypeScript project build.
- `npm test` runs the Vitest suite in `tests/frontend/kanban-core-web`.

## Structure

```text
src/
  admin/        Administrator API clients and contracts
  app/          Application shell and app-level styling
  auth/         Authentication state and session coordination
  boards/       Board API clients and workflow helpers
  components/   Shared reusable UI components
  lib/          Shared utilities and integrations
  projects/     Project API clients and membership components
  routes/       Route definitions and page-level modules
  styles/       Global styles and design tokens
```
