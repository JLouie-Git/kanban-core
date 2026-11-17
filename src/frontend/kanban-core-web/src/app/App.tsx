import { useEffect, useState } from 'react'
import { createBrowserRouter, Link, NavLink, RouterProvider, useMatch, useNavigate } from 'react-router-dom'
import { AuthProvider } from '../auth/AuthContext'
import { useAuth } from '../auth/useAuth'
import { requestSignOut } from '../auth/authSessionEvents'
import { AppRoutes } from '../routes/AppRoutes'
import { ADMIN_DASHBOARD_PATH, USER_DASHBOARD_PATH } from '../routes/dashboardPaths'
import './App.css'

type Theme = 'dark' | 'light'

const router = createBrowserRouter([{ path: '*', element: <AppContent /> }])

function App() {
  return <RouterProvider router={router} />
}

function AppContent() {
  const [theme, setTheme] = useState<Theme>(() => {
    const storedTheme = localStorage.getItem('kanban-core-theme')

    return storedTheme === 'light' || storedTheme === 'dark'
      ? storedTheme
      : 'dark'
  })

  useEffect(() => {
    document.documentElement.dataset.theme = theme
    localStorage.setItem('kanban-core-theme', theme)
  }, [theme])

  const nextTheme = theme === 'dark' ? 'light' : 'dark'

  return (
    <AuthProvider>
      <div className="app-shell">
        <AppActions
          nextTheme={nextTheme}
          onToggleTheme={() => setTheme(nextTheme)}
        />
        <AppRoutes />
        <footer className="cookie-notice">
          We use essential cookies to secure your account and browser storage to remember
          your theme and keep sign-in in sync across tabs. No optional cookies are used.
        </footer>
      </div>
    </AuthProvider>
  )
}

type AppActionsProps = {
  nextTheme: Theme
  onToggleTheme: () => void
}

export function AppActions({ nextTheme, onToggleTheme }: AppActionsProps) {
  const navigate = useNavigate()
  const isAdministrationRoute = useMatch('/administration/*') !== null
  const isAdminDashboard = useMatch(ADMIN_DASHBOARD_PATH) !== null
  const { isAdmin, logout, status, user } = useAuth()
  const [isMobileHeader, setIsMobileHeader] = useState(false)
  const isAuthenticated = status === 'authenticated'
  const displayName = user?.displayName || user?.userName || user?.email || 'Workspace'
  const dashboardLink = isAdmin ? (
    <Link to={ADMIN_DASHBOARD_PATH}>Dashboard</Link>
  ) : (
    <NavLink to={USER_DASHBOARD_PATH} end>Dashboard</NavLink>
  )
  const adminCurrent = isAdminDashboard ? 'page' : 'location'
  const adminLink = isAdmin ? (
    <Link
      to={ADMIN_DASHBOARD_PATH}
      className={isAdministrationRoute ? 'active' : undefined}
      aria-current={isAdministrationRoute ? adminCurrent : undefined}
    >
      Admin
    </Link>
  ) : null

  async function handleLogout() {
    if (!requestSignOut()) return
    await logout()
    navigate('/login', { replace: true })
  }

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') {
      return undefined
    }

    const mobileQuery = window.matchMedia('(max-width: 560px)')
    const syncMobileHeader = () => {
      setIsMobileHeader(mobileQuery.matches)
    }

    syncMobileHeader()
    mobileQuery.addEventListener('change', syncMobileHeader)

    return () => {
      mobileQuery.removeEventListener('change', syncMobileHeader)
    }
  }, [])

  return (
    <div className="app-actions" aria-label="App actions">
      {isAuthenticated ? (
        isMobileHeader ? (
          <>
            <div className="mobile-github-topbar">
              <div className="app-strip-brand">
                <span>KanbanCore</span>
                <strong>{displayName}</strong>
              </div>

              <div className="mobile-top-actions">
                <Link to="/profile" className="icon-button" aria-label="Open profile" title="Profile">
                  <ProfileIcon />
                </Link>
                <button
                  type="button"
                  className="icon-button theme-toggle"
                  onClick={onToggleTheme}
                  aria-label={`Switch to ${nextTheme} mode`}
                  title={`Switch to ${nextTheme} mode`}
                >
                  <ThemeIcon mode={nextTheme} />
                </button>
                <button
                  type="button"
                  className="icon-button"
                  onClick={() => void handleLogout()}
                  aria-label="Sign out"
                  title="Sign out"
                >
                  <SignOutIcon />
                </button>
              </div>
            </div>

            <nav className="mobile-github-tabs" aria-label="Primary navigation">
              {dashboardLink}
              <NavLink to="/projects">Projects</NavLink>
              {adminLink}
              <span aria-disabled="true">More</span>
            </nav>
          </>
        ) : (
          <>
            <div className="app-actions-main">
              <div className="app-strip-brand">
                <span>KanbanCore</span>
                <strong>{displayName}</strong>
              </div>

              <nav className="nav-links" aria-label="Primary navigation">
                {dashboardLink}
                <NavLink to="/projects">Projects</NavLink>
                {adminLink}
              </nav>
            </div>

            <div className="app-action-buttons">
              <Link
                to="/profile"
                className="icon-button"
                aria-label="Open profile"
                title="Profile"
              >
                <ProfileIcon />
              </Link>

              <button
                type="button"
                className="icon-button theme-toggle"
                onClick={onToggleTheme}
                aria-label={`Switch to ${nextTheme} mode`}
                title={`Switch to ${nextTheme} mode`}
              >
                <ThemeIcon mode={nextTheme} />
              </button>

              <button
                type="button"
                className="icon-button"
                onClick={() => void handleLogout()}
                aria-label="Sign out"
                title="Sign out"
              >
                <SignOutIcon />
              </button>
            </div>
          </>
        )
      ) : (
        <button
          type="button"
          className="icon-button theme-toggle app-public-theme-toggle"
          onClick={onToggleTheme}
          aria-label={`Switch to ${nextTheme} mode`}
          title={`Switch to ${nextTheme} mode`}
        >
          <ThemeIcon mode={nextTheme} />
        </button>
      )}
    </div>
  )
}

type ThemeIconProps = {
  mode: Theme
}

function ThemeIcon({ mode }: ThemeIconProps) {
  if (mode === 'light') {
    return (
      <svg
        className="theme-icon"
        viewBox="0 0 24 24"
        aria-hidden="true"
        focusable="false"
      >
        <circle cx="12" cy="12" r="4" />
        <path d="M12 2v2.5M12 19.5V22M4.93 4.93 6.7 6.7M17.3 17.3l1.77 1.77M2 12h2.5M19.5 12H22M4.93 19.07 6.7 17.3M17.3 6.7l1.77-1.77" />
      </svg>
    )
  }

  return (
    <svg
      className="theme-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M20.25 14.15A8 8 0 0 1 9.85 3.75 8.5 8.5 0 1 0 20.25 14.15Z" />
    </svg>
  )
}

function ProfileIcon() {
  return (
    <svg
      className="app-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M20 21a8 8 0 0 0-16 0" />
      <circle cx="12" cy="7" r="4" />
    </svg>
  )
}

function SignOutIcon() {
  return (
    <svg
      className="app-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4" />
      <path d="m16 17 5-5-5-5" />
      <path d="M21 12H9" />
    </svg>
  )
}

export default App
