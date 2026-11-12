import { EmptyState } from '../../components/StateComponents'

export function AdminDashboardPage() {
  return (
    <section className="page-panel admin-page-panel" aria-labelledby="admin-dashboard-title">
      <header className="admin-page-header">
        <h1 id="admin-dashboard-title">Admin Dashboard</h1>
        <p className="intro">Statistics and history are currently unavailable.</p>
      </header>

      <div className="admin-dashboard-sections">
        <EmptyState title="User Statistics" />
        <EmptyState title="Project Statistics" />
        <EmptyState title="User Registration History" />
        <EmptyState title="Project Creation History" />
      </div>
    </section>
  )
}
