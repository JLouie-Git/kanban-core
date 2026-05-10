import {
  Navigate,
  NavLink,
  Outlet,
  useLocation,
  useNavigate,
} from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'

export function AuthenticatedLayout() {
  const location = useLocation()
  const navigate = useNavigate()
  const { logout, status, user } = useAuth()

  if (status === 'checking') {
    return (
      <section className="page-panel auth-status-panel" aria-live="polite">
        <p className="eyebrow">KanbanCore</p>
        <h1>Restoring session</h1>
      </section>
    )
  }

  if (status === 'unauthenticated') {
    return <Navigate to="/login" replace state={{ from: location }} />
  }

  const displayName = user?.displayName || user?.userName || user?.email || 'Workspace'

  return (
    <div className="authenticated-layout">
      <aside className="app-navigation">
        <div>
          <p className="eyebrow">KanbanCore</p>
          <h1>{displayName}</h1>
        </div>

        <nav className="nav-links" aria-label="Primary navigation">
          <NavLink to="/profile">Profile</NavLink>
          <span aria-disabled="true">Projects</span>
          <span aria-disabled="true">Boards</span>
        </nav>

        <button
          type="button"
          className="logout-button"
          onClick={async () => {
            await logout()
            navigate('/login', { replace: true })
          }}
        >
          Sign out
        </button>
      </aside>

      <main className="layout-content">
        <Outlet />
      </main>
    </div>
  )
}
