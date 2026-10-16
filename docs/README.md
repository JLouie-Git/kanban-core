# Kanban Core Documentation

Kanban Core is a full-stack monorepo.

- [Backend](backend/README.md): architecture, setup, configuration, security, domain rules, complete API surface, and testing strategy.
- [Frontend](frontend/README.md): setup, routes, product workflows, session handling, UI conventions, deployment, and validation.
- [High-Level Design](backend/HLD.md): system architecture, data model, request flow, and authentication flow.
- [Authentication Email](backend/authentication-email.md): delivery configuration, link URLs, and provider limitations.
- [Security Events](backend/security-events.md): event meanings, emission rules, and commit recovery.
- [Board Real-time Infrastructure](backend/realtime.md): SignalR authentication, board subscriptions, column, status, and task synchronization after committed changes, notification contracts, client lifecycle, and delivery limitations.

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
