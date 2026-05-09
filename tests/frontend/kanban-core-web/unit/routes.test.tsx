import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '@app/auth/AuthContext'
import { AUTH_SESSION_STORAGE_KEY } from '@app/auth/authStorage'
import { AppRoutes } from '@app/routes/AppRoutes'

function renderRoute(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider>
        <AppRoutes />
      </AuthProvider>
    </MemoryRouter>,
  )
}

function jsonResponse(body: unknown, init: ResponseInit = {}) {
  return new Response(JSON.stringify(body), {
    ...init,
    headers: {
      'content-type': 'application/json',
      ...init.headers,
    },
  })
}

function storeValidSession() {
  localStorage.setItem(
    AUTH_SESSION_STORAGE_KEY,
    JSON.stringify({
      token: 'stored-token',
      expiresAt: '2099-01-01T00:00:00.000Z',
      user: null,
    }),
  )
}

function mockProfileFetch() {
  vi.stubGlobal(
    'fetch',
    vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({
        email: 'user@example.com',
        userName: 'kanban-user',
        displayName: 'Kanban User',
        phoneNumber: null,
        concurrencyStamp: 'stamp',
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
      }),
    ),
  )
}

describe('KanbanCore routing', () => {
  beforeEach(() => {
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  afterEach(() => {
    localStorage.clear()
    vi.unstubAllGlobals()
  })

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

  it('/register renders the Register page', () => {
    renderRoute('/register')

    expect(
      screen.getByRole('heading', { name: /create your account/i }),
    ).toBeInTheDocument()
  })

  it('links between login and register pages', async () => {
    renderRoute('/login')

    fireEvent.click(screen.getByRole('link', { name: /create one/i }))

    expect(
      await screen.findByRole('heading', { name: /create your account/i }),
    ).toBeInTheDocument()

    fireEvent.click(screen.getByRole('link', { name: /sign in/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
  })

  it('/profile renders inside the authenticated layout for restored sessions', async () => {
    storeValidSession()
    mockProfileFetch()

    const { container } = renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()
    expect(container.querySelector('.authenticated-layout')).toBeInTheDocument()
    expect(container.querySelector('.layout-content')).toBeInTheDocument()
  })

  it('/profile displays the navigation and logout action', async () => {
    storeValidSession()
    mockProfileFetch()

    renderRoute('/profile')

    expect(
      await screen.findByRole('navigation', { name: /primary navigation/i }),
    ).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /profile/i })).toBeInTheDocument()
    expect(screen.getByText(/projects/i)).toBeInTheDocument()
    expect(screen.getByText(/boards/i)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /sign out/i })).toBeInTheDocument()
  })

  it('/profile redirects unauthenticated users to login', async () => {
    renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
  })

  it('invalid stored sessions are cleared and redirected to login', async () => {
    storeValidSession()
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>().mockResolvedValue(
        jsonResponse(
          { error: 'Token has expired.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      ),
    )

    renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(localStorage.getItem(AUTH_SESSION_STORAGE_KEY)).toBeNull()
  })

  it('submits login credentials, stores the token, and redirects to profile', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          email: 'user@example.com',
          userName: 'kanban-user',
          displayName: 'Kanban User',
          phoneNumber: null,
          concurrencyStamp: 'stamp',
          createdAt: '2026-01-01T00:00:00Z',
          updatedAt: '2026-01-01T00:00:00Z',
        }),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/login')

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'kanban-user' },
    })
    fireEvent.change(screen.getByLabelText(/password/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()

    await waitFor(() => {
      expect(localStorage.getItem(AUTH_SESSION_STORAGE_KEY)).toContain('fresh-token')
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/login',
      expect.objectContaining({
        body: JSON.stringify({
          identifier: 'kanban-user',
          password: 'Password123!',
        }),
        method: 'POST',
      }),
    )
    expect((fetcher.mock.calls[1]?.[1]?.headers as Headers).get('authorization')).toBe(
      'Bearer fresh-token',
    )
  })

  it('displays readable login errors', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>().mockResolvedValue(
        jsonResponse(
          { error: 'Invalid username or password.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      ),
    )

    renderRoute('/login')

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'kanban-user' },
    })
    fireEvent.change(screen.getByLabelText(/password/i), {
      target: { value: 'wrong-password' },
    })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /invalid username or password/i,
    )
  })

  it('submits register details, stores the token, and redirects to profile', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'registered-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          email: 'new@example.com',
          userName: 'new-user',
          displayName: 'New User',
          phoneNumber: null,
          concurrencyStamp: 'stamp',
          createdAt: '2026-01-01T00:00:00Z',
          updatedAt: '2026-01-01T00:00:00Z',
        }),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/register')

    fireEvent.change(screen.getByLabelText(/email/i), {
      target: { value: 'new@example.com' },
    })
    fireEvent.change(screen.getByLabelText(/username/i), {
      target: { value: 'new-user' },
    })
    fireEvent.change(screen.getByLabelText(/^password$/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /create account/i }))

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()

    await waitFor(() => {
      expect(localStorage.getItem(AUTH_SESSION_STORAGE_KEY)).toContain(
        'registered-token',
      )
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/register',
      expect.objectContaining({
        body: JSON.stringify({
          email: 'new@example.com',
          username: 'new-user',
          password: 'Password123!',
        }),
        method: 'POST',
      }),
    )
    expect((fetcher.mock.calls[1]?.[1]?.headers as Headers).get('authorization')).toBe(
      'Bearer registered-token',
    )
  })

  it('displays readable register errors', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>().mockResolvedValue(
        jsonResponse(
          { error: 'Email is already registered.' },
          { status: 409, statusText: 'Conflict' },
        ),
      ),
    )

    renderRoute('/register')

    fireEvent.change(screen.getByLabelText(/email/i), {
      target: { value: 'taken@example.com' },
    })
    fireEvent.change(screen.getByLabelText(/username/i), {
      target: { value: 'taken-user' },
    })
    fireEvent.change(screen.getByLabelText(/^password$/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /create account/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /email is already registered/i,
    )
  })

  it('logout clears the stored session and returns to login', async () => {
    storeValidSession()
    mockProfileFetch()

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(localStorage.getItem(AUTH_SESSION_STORAGE_KEY)).toBeNull()
  })

  it('unknown routes render the Not Found page', () => {
    renderRoute('/not-a-real-route')

    expect(
      screen.getByRole('heading', { name: /page not found/i }),
    ).toBeInTheDocument()
  })

  it('public and authenticated layouts are separated', async () => {
    const login = renderRoute('/login')

    expect(login.container.querySelector('.public-layout')).toBeInTheDocument()
    expect(
      login.container.querySelector('.authenticated-layout'),
    ).not.toBeInTheDocument()

    login.unmount()
    storeValidSession()
    mockProfileFetch()

    const profile = renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()
    expect(
      profile.container.querySelector('.authenticated-layout'),
    ).toBeInTheDocument()
    expect(profile.container.querySelector('.public-layout')).not.toBeInTheDocument()
  })
})
