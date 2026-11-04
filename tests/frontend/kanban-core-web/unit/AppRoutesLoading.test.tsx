import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import type { ComponentType } from 'react'
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AppRoutes } from '@app/routes/AppRoutes'

const imports = vi.hoisted(() => {
  let resolveProjects!: (module: { ProjectsPage: ComponentType }) => void
  let resolveBoard!: (module: { BoardPage: ComponentType }) => void
  const projects = new Promise<{ ProjectsPage: ComponentType }>(resolve => { resolveProjects = resolve })
  const board = new Promise<{ BoardPage: ComponentType }>(resolve => { resolveBoard = resolve })
  return { projects, board, resolveProjects, resolveBoard }
})

vi.mock('@app/auth/useAuth', () => ({ useAuth: () => ({ status: 'authenticated', isAdmin: true }) }))
vi.mock('@app/routes/pages/ProjectsPage', () => imports.projects)
vi.mock('@app/routes/pages/BoardPage', () => imports.board)
vi.mock('@app/routes/pages/ProfilePage', () => ({
  ProfilePage: () => <label>Draft<input aria-label="Draft" /></label>,
}))
vi.mock('@app/routes/pages/RegisterPage', () => { throw new Error('Page download failed.') })

function renderPage(path: string) {
  const router = createMemoryRouter([{
    path: '*',
    element: <>
      <header>Workspace header<Link to="/profile">Profile</Link><Link to="/projects/project-one/boards/board-one">Board</Link></header>
      <AppRoutes />
    </>,
  }], { initialEntries: [path] })
  return render(<RouterProvider router={router} />)
}

afterEach(() => vi.restoreAllMocks())

describe('page code loading', () => {
  it('shows an initial loading state without hiding the app header', async () => {
    renderPage('/projects')
    expect(await screen.findByRole('heading', { name: 'Loading page' })).toBeInTheDocument()
    const header = screen.getByRole('banner')
    await act(async () => { imports.resolveProjects({ ProjectsPage: () => <h1>Projects ready</h1> }) })
    expect(await screen.findByRole('heading', { name: 'Projects ready' })).toBeInTheDocument()
    expect(screen.getByRole('banner')).toBe(header)
    expect(screen.queryByRole('heading', { name: 'Loading page' })).not.toBeInTheDocument()
  })

  it('keeps the current page and its draft visible while the next page code loads', async () => {
    renderPage('/profile')
    const draft = await screen.findByLabelText('Draft')
    fireEvent.change(draft, { target: { value: 'Unfinished work' } })
    const header = screen.getByRole('banner')
    fireEvent.click(screen.getByRole('link', { name: 'Board' }))
    expect(draft).toBeVisible()
    expect(draft).toHaveValue('Unfinished work')
    expect(screen.queryByRole('heading', { name: 'Loading page' })).not.toBeInTheDocument()
    await act(async () => { imports.resolveBoard({ BoardPage: () => <h1>Board ready</h1> }) })
    expect(await screen.findByRole('heading', { name: 'Board ready' })).toBeInTheDocument()
    expect(screen.getByRole('banner')).toBe(header)
  })

  it('offers recovery for a failed page download and allows navigation to another page', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    renderPage('/register')
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to load page')
    expect(screen.getByRole('button', { name: 'Reload page' })).toBeEnabled()
    const header = screen.getByRole('banner')
    fireEvent.click(screen.getByRole('link', { name: 'Profile' }))
    expect(await screen.findByLabelText('Draft')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
    expect(screen.getByRole('banner')).toBe(header)
  })
})
