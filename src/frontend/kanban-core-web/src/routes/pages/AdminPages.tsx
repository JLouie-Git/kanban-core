import { Link, useParams } from 'react-router-dom'

export function AdminHomePage() {
  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Admin overview</h1>
        <p className="intro">
          Manage users and projects from the dedicated administration area.
        </p>
      </div>

      <div className="admin-quick-links" aria-label="Admin shortcuts">
        <Link to="/admin/users">Review users</Link>
        <Link to="/admin/projects">Review projects</Link>
      </div>
    </section>
  )
}

export function AdminUsersPage() {
  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Users</h1>
        <p className="intro">
          User administration workflows will live here.
        </p>
      </div>
    </section>
  )
}

export function AdminProjectsPage() {
  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Projects</h1>
        <p className="intro">
          Project administration workflows will live here.
        </p>
      </div>
    </section>
  )
}

export function AdminProjectDetailsPage() {
  const { projectId } = useParams()

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Project details</h1>
        <p className="intro">
          Administrative project tools will be added for project {projectId}.
        </p>
      </div>
    </section>
  )
}
