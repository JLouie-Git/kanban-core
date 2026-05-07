import { useEffect, useState } from 'react'
import './App.css'

type Theme = 'dark' | 'light'

const boardColumns = [
  {
    title: 'Backlog',
    items: ['Invite first workspace users', 'Sketch board permissions'],
  },
  {
    title: 'In progress',
    items: ['Connect API authentication', 'Prepare project dashboard'],
  },
  {
    title: 'Done',
    items: ['Create frontend workspace', 'Replace Vite starter page'],
  },
]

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
  const themeIcon =
    nextTheme === 'light' ? (
      <svg
        className="theme-icon"
        viewBox="0 0 24 24"
        aria-hidden="true"
        focusable="false"
      >
        <circle cx="12" cy="12" r="4" />
        <path d="M12 2v2.5M12 19.5V22M4.93 4.93 6.7 6.7M17.3 17.3l1.77 1.77M2 12h2.5M19.5 12H22M4.93 19.07 6.7 17.3M17.3 6.7l1.77-1.77" />
      </svg>
    ) : (
      <svg
        className="theme-icon"
        viewBox="0 0 24 24"
        aria-hidden="true"
        focusable="false"
      >
        <path d="M20.25 14.15A8 8 0 0 1 9.85 3.75 8.5 8.5 0 1 0 20.25 14.15Z" />
      </svg>
    )

  return (
    <main className="app-shell">
      <div className="app-actions">
        <button
          type="button"
          className="theme-toggle"
          onClick={() => setTheme(nextTheme)}
          aria-label={`Switch to ${nextTheme} mode`}
          title={`Switch to ${nextTheme} mode`}
        >
          {themeIcon}
        </button>
      </div>

      <section className="workspace-panel" aria-labelledby="app-title">
        <div className="workspace-copy">
          <p className="eyebrow">KanbanCore frontend</p>
          <h1 id="app-title">Project boards are getting their first home.</h1>
          <p className="intro">
            This React and TypeScript shell is ready for the next KanbanCore
            screens: authentication, projects, boards, columns, and tasks.
          </p>
        </div>

        <div className="status-strip" aria-label="Frontend setup status">
          <span>Vite</span>
          <span>React</span>
          <span>TypeScript</span>
        </div>
      </section>

      <section className="board-preview" aria-label="Kanban board preview">
        {boardColumns.map((column) => (
          <article className="board-column" key={column.title}>
            <h2>{column.title}</h2>
            <div className="task-list">
              {column.items.map((item) => (
                <div className="task-card" key={item}>
                  {item}
                </div>
              ))}
            </div>
          </article>
        ))}
      </section>
    </main>
  )
}

export default App
