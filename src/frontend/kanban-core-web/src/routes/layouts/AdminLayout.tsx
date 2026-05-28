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
      <header className="admin-control-bar">
        <div className="admin-control-heading">
          <span className="admin-control-icon" aria-hidden="true">
            <svg viewBox="0 0 24 24" focusable="false">
              <path d="M12 3 19 6v5c0 4.6-2.8 8.4-7 10-4.2-1.6-7-5.4-7-10V6l7-3Z" />
              <path d="m9.5 12 1.6 1.6 3.4-3.6" />
            </svg>
          </span>
          <span className="admin-control-text">
            <span>Admin</span>
            <strong>Control center</strong>
          </span>
        </div>

        <nav className="admin-nav" aria-label="Admin navigation">
          <NavLink to="/admin" end>Overview</NavLink>
          <NavLink to="/admin/users">Users</NavLink>
          <NavLink to="/admin/projects" end>Projects</NavLink>
        </nav>
      </header>

      <main className="admin-content">
        <Outlet />
      </main>
    </div>
  )
}
