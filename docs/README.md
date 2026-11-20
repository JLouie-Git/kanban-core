# Kanban Core Documentation

Kanban Core is a full-stack monorepo.

- [Backend](backend/README.md): architecture, setup, configuration, security, domain rules, complete API surface, and testing strategy.
- [Frontend](frontend/README.md): setup, routes, product workflows, session handling, UI conventions, deployment, and validation.
- [Dashboards](dashboards.md): features, navigation, API contracts, authorization, lifecycle rules, and analytics caching.
- [High-Level Design](backend/HLD.md): system architecture, data model, request flow, and authentication flow.
- [Authentication Email](backend/authentication-email.md): delivery configuration, link URLs, and provider limitations.
- [Security Events](backend/security-events.md): event meanings, emission rules, and commit recovery.
- [Board Real-time Infrastructure](backend/realtime.md): SignalR authentication, board subscriptions, column, status, and task synchronization after committed changes, notification contracts, client lifecycle, and delivery limitations.

## Dashboards

- **Admin Dashboard:** platform-wide user and project statistics, registration and project creation charts, and links to filtered management pages. Requires an active administrator.
- **User Dashboard:** personal statistics, recent project and assigned-task previews, project progress, and a current-state task completion timeline. Available to all authenticated users, including administrators.
- Both dashboards use independent loading and retries. See the [Dashboard guide](dashboards.md) for data definitions, date ranges, API responses, and access restrictions.

## Repository Layout

```text
src/
  backend/
  frontend/

tests/
  backend/
  frontend/

tools/
  scripts/
```
