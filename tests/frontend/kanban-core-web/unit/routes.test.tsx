import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import { AppRoutes } from '@app/routes/AppRoutes'

function renderRoute(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AppRoutes />
    </MemoryRouter>,
  )
}

describe('KanbanCore routing', () => {
  it('/login renders the Login page', () => {
    renderRoute('/login')

    expect(
      screen.getByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
  })

  it('/login does not render the authenticated navigation placeholder', () => {
    renderRoute('/login')

    expect(
      screen.queryByRole('navigation', { name: /primary navigation/i }),
    ).not.toBeInTheDocument()
  })

  it('/profile renders inside the authenticated layout', () => {
    const { container } = renderRoute('/profile')

    expect(
      screen.getByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()
    expect(container.querySelector('.authenticated-layout')).toBeInTheDocument()
    expect(container.querySelector('.layout-content')).toBeInTheDocument()
  })

  it('/profile displays the navigation placeholder', () => {
    renderRoute('/profile')

    expect(
      screen.getByRole('navigation', { name: /primary navigation/i }),
    ).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /profile/i })).toBeInTheDocument()
    expect(screen.getByText(/projects/i)).toBeInTheDocument()
    expect(screen.getByText(/boards/i)).toBeInTheDocument()
  })

  it('unknown routes render the Not Found page', () => {
    renderRoute('/not-a-real-route')

    expect(
      screen.getByRole('heading', { name: /page not found/i }),
    ).toBeInTheDocument()
  })

  it('public and authenticated layouts are separated', () => {
    const login = renderRoute('/login')

    expect(login.container.querySelector('.public-layout')).toBeInTheDocument()
    expect(
      login.container.querySelector('.authenticated-layout'),
    ).not.toBeInTheDocument()

    login.unmount()

    const profile = renderRoute('/profile')

    expect(
      profile.container.querySelector('.authenticated-layout'),
    ).toBeInTheDocument()
    expect(profile.container.querySelector('.public-layout')).not.toBeInTheDocument()
  })
})
