# KanbanCore Frontend

React and TypeScript frontend for KanbanCore, built with Vite.

## Development

```powershell
cd src\frontend\kanban-core-web
npm install
npm run dev
```

The dev server starts at the local URL printed by Vite, usually
`http://localhost:5173/`.

## Scripts

- `npm run dev` starts the local Vite development server.
- `npm run build` type-checks and creates a production build.
- `npm run preview` serves the production build locally.
- `npm run lint` runs ESLint.
- `npm run typecheck` runs the TypeScript project build.

## Structure

```text
src/
  app/          Application shell and app-level styling
  components/   Shared reusable UI components
  features/     Feature-specific modules
  lib/          Shared utilities and integrations
  routes/       Route definitions and page-level modules
  styles/       Global styles and design tokens
```
