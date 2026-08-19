import {
  Navigate,
  Outlet,
  useLocation,
} from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { LoadingState } from '../../components/StateComponents'

export function AuthenticatedLayout() {
  const location = useLocation()
  const { status } = useAuth()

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

  return (
    <div className="authenticated-layout">
      <main className="layout-content">
        <Outlet />
      </main>
    </div>
  )
}
