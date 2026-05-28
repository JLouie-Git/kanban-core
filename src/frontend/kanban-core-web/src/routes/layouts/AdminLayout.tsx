import { Navigate, NavLink, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'

export function AdminLayout() {
  const location = useLocation()
  const { isAdmin } = useAuth()

  if (!isAdmin) {
    return <Navigate to="/projects" replace state={{ unauthorizedFrom: location }} />
  }

  return (
    <div className="admin-layout">
      <aside className="admin-sidebar" aria-label="Admin navigation">
        <div className="admin-sidebar-heading">
          <span>Admin</span>
          <strong>Control center</strong>
        </div>

        <nav className="admin-nav" aria-label="Admin navigation">
          <NavLink to="/admin" end>Overview</NavLink>
          <NavLink to="/admin/users">Users</NavLink>
          <NavLink to="/admin/projects" end>Projects</NavLink>
        </nav>
      </aside>

      <main className="admin-content">
        <Outlet />
      </main>
    </div>
  )
}
