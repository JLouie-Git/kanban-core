# KanbanCore Frontend

React and TypeScript frontend for KanbanCore, built with Vite.

See the [frontend developer manual](../../../docs/frontend/README.md) for configuration, routes, workflows, deployment, and troubleshooting.

## Quick Start

1. Start the API using the [backend setup instructions](../../../docs/backend/README.md#setup-instructions).
2. Open this workspace from the repository root:

   ```powershell
   cd src\frontend\kanban-core-web
   ```

3. Install dependencies:

   ```powershell
   npm install
   ```

4. Trust and export the HTTPS development certificate:

   ```powershell
   dotnet dev-certs https --trust
   New-Item -ItemType Directory -Force .certs
   dotnet dev-certs https --export-path .certs/localhost.pem --format PEM --no-password
   ```

5. Start Vite:

   ```powershell
   npm run dev
   ```

- The frontend runs at `https://localhost:5173`.
- Development API requests are proxied to `http://localhost:5102`.
- Port 5173 must be available.

## Validation

Run these commands from this workspace:

```powershell
npm test
npm run lint
npm run typecheck
npm run build
```

See the [script reference](../../../docs/frontend/README.md#scripts-and-validation) for command details.
