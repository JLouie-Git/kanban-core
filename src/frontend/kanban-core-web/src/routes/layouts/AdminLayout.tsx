import { useEffect, useState } from 'react'
import { Navigate, NavLink, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { ADMIN_DASHBOARD_PATH } from '../dashboardPaths'

export function AdminLayout() {
  const location = useLocation()
  const { isAdmin } = useAuth()
  const [isMobileControlEnabled, setIsMobileControlEnabled] = useState(false)
  const [isMobileControlOpen, setIsMobileControlOpen] = useState(false)

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') {
      return undefined
    }

    const mobileQuery = window.matchMedia('(max-width: 560px)')
    const syncMobileControl = () => {
      setIsMobileControlEnabled(mobileQuery.matches)
      if (!mobileQuery.matches) {
        setIsMobileControlOpen(false)
      }
    }

    syncMobileControl()
    mobileQuery.addEventListener('change', syncMobileControl)

    return () => {
      mobileQuery.removeEventListener('change', syncMobileControl)
    }
  }, [])

  if (!isAdmin) {
    return <Navigate to="/projects" replace state={{ unauthorizedFrom: location }} />
  }

  return (
    <div className={isMobileControlEnabled && isMobileControlOpen ? 'admin-layout is-admin-control-open' : 'admin-layout'}>
      <header className="admin-control-bar">
        {isMobileControlEnabled ? (
          <button
            type="button"
            className="admin-control-toggle"
            onClick={() => setIsMobileControlOpen((isOpen) => !isOpen)}
            aria-expanded={isMobileControlOpen}
            aria-controls="admin-navigation"
          >
            <AdminControlHeading />
            <AdminControlChevron />
          </button>
        ) : (
          <div className="admin-control-label">
            <AdminControlHeading />
          </div>
        )}

        <nav id="admin-navigation" className="admin-nav" aria-label="Admin navigation">
          <NavLink to={ADMIN_DASHBOARD_PATH} end>Dashboard</NavLink>
          <NavLink to="/administration/users">Users</NavLink>
          <NavLink to="/administration/projects" end>Projects</NavLink>
        </nav>
      </header>

      <main className="admin-content">
        <Outlet />
      </main>
    </div>
  )
}

function AdminControlHeading() {
  return (
    <span className="admin-control-heading">
      <span className="admin-control-icon" aria-hidden="true">
        <svg viewBox="0 0 24 24" focusable="false">
          <path d="M12 3 19 6v5c0 4.6-2.8 8.4-7 10-4.2-1.6-7-5.4-7-10V6l7-3Z" />
          <path d="m9.5 12 1.6 1.6 3.4-3.6" />
        </svg>
      </span>
      <span className="admin-control-text">
        <span>Admin</span>
        <strong>Control Center</strong>
      </span>
    </span>
  )
}

function AdminControlChevron() {
  return (
    <span className="admin-control-chevron" aria-hidden="true">
      <svg viewBox="0 0 24 24" focusable="false">
        <path d="m6 9 6 6 6-6" />
      </svg>
    </span>
  )
}
