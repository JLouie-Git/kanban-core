import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '@app/auth/AuthContext'
import { clearAuthSession, loadAuthSession } from '@app/auth/authStorage'
import { getRefreshDelay } from '@app/auth/refreshSchedule'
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

function profileResponse() {
  return jsonResponse({
    email: 'user@example.com',
    userName: 'kanban-user',
    displayName: 'Kanban User',
    phoneNumber: null,
    concurrencyStamp: 'stamp',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
  })
}

function mockUnauthenticatedRefresh() {
  vi.stubGlobal(
    'fetch',
    vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse(
        { error: 'Invalid refresh token.' },
        { status: 401, statusText: 'Unauthorized' },
      ),
    ),
  )
}

describe('KanbanCore routing', () => {
  beforeEach(() => {
    clearAuthSession()
    vi.unstubAllGlobals()
    mockUnauthenticatedRefresh()
  })

  afterEach(() => {
    clearAuthSession()
    vi.useRealTimers()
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

  it('/profile restores sessions through the refresh cookie', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    const { container } = renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()
    expect(container.querySelector('.authenticated-layout')).toBeInTheDocument()
    expect(container.querySelector('.layout-content')).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/refresh',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
  })

  it('/profile displays the navigation and logout action', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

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

  it('invalid refresh cookies are cleared and redirected to login', async () => {
    renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
  })

  it('submits login credentials, keeps token in memory, and redirects to profile', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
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
      expect(loadAuthSession()?.token).toBe('fresh-token')
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/login',
      expect.objectContaining({
        body: JSON.stringify({
          identifier: 'kanban-user',
          password: 'Password123!',
        }),
        credentials: 'include',
        method: 'POST',
      }),
    )
    expect((fetcher.mock.calls[2]?.[1]?.headers as Headers).get('authorization')).toBe(
      'Bearer fresh-token',
    )
  })

  it('completes login when profile loading fails after token issuance', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Profile unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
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
    expect(loadAuthSession()?.token).toBe('fresh-token')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('does not let a late restore failure clear a successful login', async () => {
    let rejectRefresh!: (error: Error) => void
    const refreshPromise = new Promise<Response>((_, reject) => {
      rejectRefresh = reject
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockReturnValueOnce(refreshPromise)
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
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

    rejectRefresh(new Error('refresh failed late'))

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: /^profile$/i })).toBeInTheDocument()
    })
    expect(screen.queryByRole('heading', { name: /sign in to kanbancore/i }))
      .not.toBeInTheDocument()
    expect(loadAuthSession()?.token).toBe('fresh-token')
  })

  it('does not let a late restore success overwrite a successful login', async () => {
    let resolveRefresh!: (response: Response) => void
    const refreshPromise = new Promise<Response>((resolve) => {
      resolveRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockReturnValueOnce(refreshPromise)
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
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
    expect(loadAuthSession()?.token).toBe('fresh-token')

    await act(async () => {
      resolveRefresh(
        jsonResponse({
          token: 'stale-restore-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      await refreshPromise
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('fresh-token')
    })
    expect(fetcher).toHaveBeenCalledTimes(3)
    expect(screen.getByRole('heading', { name: /^profile$/i })).toBeInTheDocument()
  })

  it('does not let a failed login cancel a pending successful restore', async () => {
    let resolveRefresh!: (response: Response) => void
    const refreshPromise = new Promise<Response>((resolve) => {
      resolveRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockReturnValueOnce(refreshPromise)
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid username or password.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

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
    expect(loadAuthSession()).toBeNull()

    await act(async () => {
      resolveRefresh(
        jsonResponse({
          token: 'restored-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      await refreshPromise
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('restored-token')
    })
    expect(screen.getByRole('heading', { name: /^profile$/i })).toBeInTheDocument()
  })

  it('refreshes the access token before it expires during an active session', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: new Date(Date.now() + 5 * 60_000).toISOString(),
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'renewed-token',
          expiresAt: new Date(Date.now() + 10 * 60_000).toISOString(),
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
    expect(loadAuthSession()?.token).toBe('fresh-token')

    await act(async () => {
      await vi.advanceTimersByTimeAsync(4 * 60_000)
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('renewed-token')
    })
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/refresh',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
    expect(fetcher).toHaveBeenCalledTimes(4)
  })

  it('uses a minimum refresh delay when token expiry is inside the skew window', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    expect(getRefreshDelay(new Date(Date.now() + 30_000).toISOString()))
      .toBe(30_000)
    expect(getRefreshDelay('not-a-date')).toBe(30_000)
  })

  it('does not let slow profile loading restore an older token after refresh', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    let resolveProfile!: (response: Response) => void
    const profilePromise = new Promise<Response>((resolve) => {
      resolveProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'older-token',
          expiresAt: new Date(Date.now() + 30_000).toISOString(),
        }),
      )
      .mockReturnValueOnce(profilePromise)
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'rotated-token',
          expiresAt: new Date(Date.now() + 5 * 60_000).toISOString(),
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
    expect(loadAuthSession()?.token).toBe('older-token')

    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000)
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('rotated-token')
    })

    await act(async () => {
      resolveProfile(profileResponse())
      await profilePromise
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('rotated-token')
    })
  })

  it('keeps the session and retries when scheduled refresh has a transient error', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'fresh-token',
          expiresAt: new Date(Date.now() + 5 * 60_000).toISOString(),
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Refresh service unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'renewed-token',
          expiresAt: new Date(Date.now() + 10 * 60_000).toISOString(),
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
    expect(loadAuthSession()?.token).toBe('fresh-token')

    await act(async () => {
      await vi.advanceTimersByTimeAsync(4 * 60_000)
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledTimes(4)
    })
    expect(loadAuthSession()?.token).toBe('fresh-token')
    expect(screen.getByRole('heading', { name: /^profile$/i })).toBeInTheDocument()

    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000)
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('renewed-token')
    })
    expect(fetcher).toHaveBeenCalledTimes(5)
  })

  it('displays readable login errors', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>()
        .mockResolvedValueOnce(
          jsonResponse(
            { error: 'Invalid refresh token.' },
            { status: 401, statusText: 'Unauthorized' },
          ),
        )
        .mockResolvedValueOnce(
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

  it('submits register details, keeps token in memory, and redirects to profile', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'registered-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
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
      expect(loadAuthSession()?.token).toBe('registered-token')
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/register',
      expect.objectContaining({
        body: JSON.stringify({
          email: 'new@example.com',
          username: 'new-user',
          password: 'Password123!',
        }),
        credentials: 'include',
        method: 'POST',
      }),
    )
    expect((fetcher.mock.calls[2]?.[1]?.headers as Headers).get('authorization')).toBe(
      'Bearer registered-token',
    )
  })

  it('completes registration when profile loading fails after token issuance', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'registered-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Profile unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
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
    expect(loadAuthSession()?.token).toBe('registered-token')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('displays readable register errors', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>()
        .mockResolvedValueOnce(
          jsonResponse(
            { error: 'Invalid refresh token.' },
            { status: 401, statusText: 'Unauthorized' },
          ),
        )
        .mockResolvedValueOnce(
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

  it('logout revokes the refresh cookie and clears memory state', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/auth/logout',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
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

    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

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
