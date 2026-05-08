import { NavLink, Outlet } from 'react-router-dom'

export function AuthenticatedLayout() {
  return (
    <div className="authenticated-layout">
      <aside className="app-navigation">
        <div>
          <p className="eyebrow">KanbanCore</p>
          <h1>Workspace</h1>
        </div>

        <nav className="nav-links" aria-label="Primary navigation">
          <NavLink to="/profile">Profile</NavLink>
          <span aria-disabled="true">Projects</span>
          <span aria-disabled="true">Boards</span>
        </nav>
      </aside>

      <main className="layout-content">
        <Outlet />
      </main>
    </div>
  )
}
