import {
  Navigate,
  NavLink,
  Outlet,
  useLocation,
  useNavigate,
} from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { LoadingState } from '../../components/StateComponents'

export function AuthenticatedLayout() {
  const location = useLocation()
  const navigate = useNavigate()
  const { logout, status, user } = useAuth()

  if (status === 'checking') {
    return (
      <section className="page-panel auth-status-panel">
        <p className="eyebrow">KanbanCore</p>
        <LoadingState
          title="Restoring session"
          message="Checking whether your workspace session is still active."
        />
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
          <NavLink to="/projects">Projects</NavLink>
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
