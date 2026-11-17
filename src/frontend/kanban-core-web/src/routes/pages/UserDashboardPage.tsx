import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { ADMIN_DASHBOARD_PATH } from '../dashboardPaths'

const dashboardSections = [
  { id: 'personal-statistics', title: 'Personal Statistics', description: 'Your project and task totals.' },
  { id: 'my-projects', title: 'My Projects', description: 'Projects you own or have joined.' },
  { id: 'my-assigned-tasks', title: 'My Assigned Tasks', description: 'Tasks assigned to you across projects.' },
  { id: 'project-progress', title: 'Project Progress', description: 'Task outcomes for a selected project.' },
  { id: 'task-completion-timeline', title: 'Task Completion Timeline', description: 'Your completed tasks over time.' },
]

export function UserDashboardPage() {
  const { isAdmin } = useAuth()

  return (
    <section className="page-panel user-dashboard" aria-labelledby="user-dashboard-title">
      <header className="dashboard-heading-row">
        <h1 id="user-dashboard-title">User Dashboard</h1>
        {isAdmin ? <Link className="button-link" to={ADMIN_DASHBOARD_PATH}>Admin Dashboard</Link> : null}
      </header>

      <div className="user-dashboard-sections">
        {dashboardSections.map(({ id, title, description }) => (
          <section key={id} className="state-panel user-dashboard-section" aria-labelledby={id}>
            <h2 id={id}>{title}</h2>
            <p>{description}</p>
          </section>
        ))}
      </div>
    </section>
  )
}
