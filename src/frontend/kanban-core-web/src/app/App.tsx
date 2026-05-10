import { useEffect, useState } from 'react'
import { BrowserRouter } from 'react-router-dom'
import { AuthProvider } from '../auth/AuthContext'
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
      <div className="app-shell">
        <div className="app-actions">
          <button
            type="button"
            className="theme-toggle"
            onClick={() => setTheme(nextTheme)}
            aria-label={`Switch to ${nextTheme} mode`}
            title={`Switch to ${nextTheme} mode`}
          >
            <ThemeIcon mode={nextTheme} />
          </button>
        </div>

        <AuthProvider>
          <AppRoutes />
        </AuthProvider>
      </div>
    </BrowserRouter>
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

export default App
