# Kanban Core Documentation

KanbanCore is a project collaboration application built with ASP.NET Core, React, TypeScript, and PostgreSQL. The backend API and frontend application live in the same repository.

## Start here

1. [Set up the backend](backend/README.md#setup-instructions): start PostgreSQL and the local email inbox, configure the API, and prepare the database tables.
2. [Run the API](backend/README.md#how-to-run-the-api), then [set up and run the frontend](frontend/README.md#development-setup).
3. Read [project and membership rules](backend/README.md#project-and-membership-rules), then use the [Dashboard guide](dashboards.md) to understand what each account can see.
4. Before submitting a change, run the [backend tests](backend/README.md#how-to-run-the-api) and [frontend checks](frontend/README.md#scripts-and-validation).

## Find the right guide

| Guide | Use it to answer |
|---|---|
| [Backend README](backend/README.md) | How do I configure and run the API? What are the business rules, endpoints, and error responses? |
| [Frontend README](frontend/README.md) | How do I run the UI? Where are the routes, API calls, forms, and loading states? |
| [Dashboards](dashboards.md) | What do the cards and charts count? Which records can the user see? Which APIs does each section call? |
| [High-Level Design](backend/HLD.md) | How do the application layers, database, and authentication flow fit together? |
| [Authentication Email](backend/authentication-email.md) | How do registration, verification, and password-recovery emails reach an inbox? |
| [Activity History Model](backend/activity-history-model.md) | What changes are recorded in account, project, board, and task history? |
| [Security Events](backend/security-events.md) | Which security events are logged, and how should they be investigated? |
| [Board Real-time Infrastructure](backend/realtime.md) | How do board changes reach other open sessions, and what happens after a connection failure? |

## Dashboards

- **Admin Dashboard:** platform-wide user and project statistics, registration and project creation charts, and links to filtered management pages. Requires an active administrator.
- **User Dashboard:** personal statistics, recent project and assigned-task previews, project progress, and a current-state task completion timeline. Available to all authenticated users, including administrators.
- Each dashboard section loads separately. Retrying a failed chart or list does not reload the other sections. See the [Dashboard guide](dashboards.md) for count definitions, date ranges, API responses, and access rules.

## Dependency maintenance

- **Dependency Audit** runs on pushes and pull requests targeting `development` or `main`, daily at **09:17 Asia/Singapore**, and manually from the Actions tab. Scheduled runs audit the latest default-branch commit; the workflow must be merged into `main` before its schedule is active.
- npm checks the committed lockfile, including development dependencies. NuGet checks direct and transitive packages in all backend and test projects. Any reported vulnerability fails the audit, as do advisory-fetch errors. Audits do not install npm packages, run package scripts, or change package versions.
- Dependabot checks npm, NuGet, and GitHub Actions versions weekly on Mondays at **09:30 Asia/Singapore**, opening pull requests against `development`. Minor and patch updates are grouped by ecosystem; major updates remain separate. Updates require review and the existing CI checks.
- Enable **Dependabot alerts** and **Dependabot security updates** in the repository's security settings for advisory-driven alerts and security pull requests against the default branch. Those settings are separate from the version-update configuration. Check your GitHub Actions and Dependabot notification preferences to receive failures and alerts.
- GitHub automatically disables scheduled workflows in public repositories after **60 days without repository activity**. Check and re-enable the schedule after a long pause; a scheduled workflow is not an indefinite inactivity alert. See [GitHub's schedule limits](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#schedule).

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
