import { useEffect, useState } from 'react'
import { BrowserRouter, Link, NavLink, useNavigate } from 'react-router-dom'
import { AuthProvider } from '../auth/AuthContext'
import { useAuth } from '../auth/useAuth'
import { AppRoutes } from '../routes/AppRoutes'
import './App.css'

type Theme = 'dark' | 'light'

function App() {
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
    <BrowserRouter>
      <AuthProvider>
        <div className="app-shell">
          <AppActions
            nextTheme={nextTheme}
            onToggleTheme={() => setTheme(nextTheme)}
          />
          <AppRoutes />
        </div>
      </AuthProvider>
    </BrowserRouter>
  )
}

type AppActionsProps = {
  nextTheme: Theme
  onToggleTheme: () => void
}

export function AppActions({ nextTheme, onToggleTheme }: AppActionsProps) {
  const navigate = useNavigate()
  const { isAdmin, logout, status, user } = useAuth()
  const isAuthenticated = status === 'authenticated'
  const displayName = user?.displayName || user?.userName || user?.email || 'Workspace'

  return (
    <div className="app-actions" aria-label="App actions">
      <div className="app-actions-main">
        {isAuthenticated ? (
          <>
            <div className="app-strip-brand">
              <span>KanbanCore</span>
              <strong>{displayName}</strong>
            </div>

            <nav className="nav-links" aria-label="Primary navigation">
              <NavLink to="/projects">Projects</NavLink>
              {isAdmin ? <NavLink to="/administration">Admin</NavLink> : null}
              <span aria-disabled="true">Boards</span>
            </nav>
          </>
        ) : null}
      </div>

      <div className="app-action-buttons">
        {isAuthenticated ? (
          <Link
            to="/profile"
            className="icon-button"
            aria-label="Open profile"
            title="Profile"
          >
            <ProfileIcon />
          </Link>
        ) : null}

        <button
          type="button"
          className="icon-button theme-toggle"
          onClick={onToggleTheme}
          aria-label={`Switch to ${nextTheme} mode`}
          title={`Switch to ${nextTheme} mode`}
        >
          <ThemeIcon mode={nextTheme} />
        </button>

        {isAuthenticated ? (
          <button
            type="button"
            className="icon-button"
            onClick={async () => {
              await logout()
              navigate('/login', { replace: true })
            }}
            aria-label="Sign out"
            title="Sign out"
          >
            <SignOutIcon />
          </button>
        ) : null}
      </div>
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
