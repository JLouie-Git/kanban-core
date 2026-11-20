import { TestRouter as MemoryRouter } from './TestRouter'
import { act, createEvent, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useLocation, useNavigate } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '@app/auth/AuthContext'
import { clearAuthSession, loadAuthSession } from '@app/auth/authStorage'
import { getLoginRevision } from '@app/auth/authSessionEvents'
import { handleUnauthorized } from '@app/auth/authUnauthorized'
import { getRefreshDelay } from '@app/auth/refreshSchedule'
import { AppActions } from '@app/app/App'
import { AppRoutes } from '@app/routes/AppRoutes'
import { getTaskMutationRecovery } from '@app/boards/boardTaskRecovery'
import { ApiError } from '@app/lib/api'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'

const realtime = vi.hoisted(() => ({ invalidate: undefined as undefined | ((event: BoardInvalidation) => void) }))
// Keep board workflow tests independent of the separately tested comments reader.
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  createTaskComment: vi.fn(),
  getTaskComments: async () => ({ items: [], nextCursor: null }),
  getTaskCommentRevisions: async () => [],
}))

vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string | undefined, onInvalidate: (event: BoardInvalidation) => void) => {
    realtime.invalidate = onInvalidate
  },
}))

function expectDrawerReturnAction(drawer: HTMLElement, label: string) {
  const backdrop = drawer.parentElement!
  fireEvent.mouseDown(backdrop)
  fireEvent.mouseUp(backdrop)
  fireEvent.click(backdrop)
  expect(drawer).toBeInTheDocument()
  const action = within(drawer).getByRole('button', { name: label })
  expect(action).toHaveAttribute('title', 'Return')
  expect(action.closest('nav')).toHaveClass('board-drawer-action-rail')
  expect(action.previousElementSibling).toHaveClass('project-side-action-separator')
  expect(drawer.querySelector('.project-drawer-header .project-drawer-close')).toBeNull()
}

function renderRoute(path: string, returnPath?: string) {
  return render(
    <MemoryRouter initialEntries={[returnPath ? { pathname: path, state: { from: { pathname: returnPath, search: '', hash: '' } } } : path]}>
      <AuthProvider>
        <AppActions nextTheme="light" onToggleTheme={() => undefined} />
        <AppRoutes />
      </AuthProvider>
    </MemoryRouter>,
  )
}

function ProjectRouteChanger({ to }: { to: string }) {
  const navigate = useNavigate()

  return (
    <button type="button" onClick={() => navigate(to)}>
      Open missing project
    </button>
  )
}

function PathProbe() {
  const location = useLocation()

  return <output aria-label="Current path">{`${location.pathname}${location.search}`}</output>
}

function BackButton() {
  const navigate = useNavigate()

  return (
    <button type="button" onClick={() => navigate(-1)}>
      Go back
    </button>
  )
}

function renderRouteWithPathProbe(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider>
        <AppActions nextTheme="light" onToggleTheme={() => undefined} />
        <PathProbe />
        <AppRoutes />
      </AuthProvider>
    </MemoryRouter>,
  )
}

function renderRouteWithHistoryControls(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider>
        <AppActions nextTheme="light" onToggleTheme={() => undefined} />
        <BackButton />
        <PathProbe />
        <AppRoutes />
      </AuthProvider>
    </MemoryRouter>,
  )
}

function renderProjectRouteWithChanger(path: string, nextPath: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AuthProvider>
        <AppActions nextTheme="light" onToggleTheme={() => undefined} />
        <ProjectRouteChanger to={nextPath} />
        <AppRoutes />
      </AuthProvider>
    </MemoryRouter>,
  )
}

async function openEditProfileModal() {
  fireEvent.click(await screen.findByRole('button', { name: /edit profile/i }))
  return screen.getByRole('dialog', { name: /edit profile/i })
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

function profileResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    email: 'user@example.com',
    userName: 'kanban-user',
    displayName: 'Kanban User',
    phoneNumber: '+15551234567',
    concurrencyStamp: 'stamp',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    ...overrides,
  })
}

function jwtWithClaims(claims: Record<string, unknown>) {
  const encode = (value: Record<string, unknown>) =>
    btoa(JSON.stringify(value))
      .replace(/\+/g, '-')
      .replace(/\//g, '_')
      .replace(/=+$/g, '')

  return `${encode({ alg: 'none', typ: 'JWT' })}.${encode(claims)}.`
}

function projectsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        id: '11111111-1111-1111-1111-111111111111',
        name: 'Launch Roadmap',
        description: 'Coordinate the launch milestones.',
        isActive: true,
        updatedAt: '2026-05-10T00:00:00Z',
        boardCount: 5,
        memberCount: 12,
      },
      {
        id: '22222222-2222-2222-2222-222222222222',
        name: 'Archived Migration',
        description: '',
        isActive: false,
        updatedAt: '2026-04-20T00:00:00Z',
        boardCount: 1,
        memberCount: 1,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function projectDetailsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    name: 'Launch Roadmap',
    description: 'Coordinate the launch milestones.',
    isActive: true,
    isOwner: false,
    isActiveMember: true,
    startDate: '2026-05-01T00:00:00Z',
    endDate: null,
    createdAt: '2026-04-01T00:00:00Z',
    updatedAt: '2026-05-10T00:00:00Z',
    deactivatedAt: null,
    owner: {
      userId: 'owner-user',
      displayName: 'Ada Owner',
      userName: 'ada-owner',
      email: 'ada@example.com',
    },
    version: 1,
    ...overrides,
  })
}

function projectMembersResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        userId: 'owner-user',
        displayName: 'Ada Owner',
        userName: 'ada-owner',
        email: 'ada@example.com',
        projectRole: 'Owner',
        joinedAt: '2026-04-01T00:00:00Z',
        leftAt: null,
        isActive: true,
      },
      {
        userId: 'former-member',
        displayName: 'Former Member',
        userName: 'former-member',
        email: 'former@example.com',
        projectRole: 'Member',
        joinedAt: '2026-04-03T00:00:00Z',
        leftAt: '2026-04-10T00:00:00Z',
        isActive: false,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function activeProjectMembersResponse(overrides: Record<string, unknown> = {}) {
  return projectMembersResponse({
    items: [
      {
        userId: 'owner-user',
        displayName: 'Ada Owner',
        userName: 'ada-owner',
        email: 'ada@example.com',
        projectRole: 'Owner',
        joinedAt: '2026-04-01T00:00:00Z',
        leftAt: null,
        isActive: true,
      },
      {
        userId: 'grace-user',
        displayName: 'Grace Hopper',
        userName: 'grace',
        email: 'grace@example.com',
        projectRole: 'Member',
        joinedAt: '2026-04-02T00:00:00Z',
        leftAt: null,
        isActive: true,
      },
    ],
    page: 1,
    pageSize: 8,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function projectBoardsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Delivery Board',
        startDate: '2026-05-01T00:00:00Z',
        endDate: '2026-06-01T00:00:00Z',
        status: 'InProgress',
        isActive: true,
        taskCount: 12,
      },
      {
        id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        name: 'Retrospective Board',
        startDate: null,
        endDate: null,
        status: 'NotStarted',
        isActive: false,
        taskCount: 1,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function boardDetailsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    name: 'Delivery Board',
    description: 'Coordinate delivery tasks.',
    startDate: '2026-05-01T00:00:00Z',
    endDate: '2026-06-01T00:00:00Z',
    status: 'InProgress',
    isActive: true,
    createdAt: '2026-04-01T00:00:00Z',
    updatedAt: '2026-05-10T00:00:00Z',
    version: 7,
    ...overrides,
  })
}

function boardWorkspaceSummaryResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    projectId: '11111111-1111-1111-1111-111111111111',
    name: 'Delivery Board',
    status: 'InProgress',
    isActive: true,
    isOwner: false,
    isActiveMember: false,
    isProjectActive: true,
    ...overrides,
  })
}

function boardColumnsResponse(overrides: unknown[] = [
  {
    id: 'column-todo',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    name: 'Todo',
    order: 1,
    version: 1,
    isActive: true,
  },
  {
    id: 'column-doing',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    name: 'Doing',
    order: 2,
    version: 1,
    isActive: true,
  },
], isActiveOverride?: boolean) {
  return jsonResponse(overrides.map((column) => (
    column !== null
      && typeof column === 'object'
      && !Array.isArray(column)
      && (isActiveOverride !== undefined || !('isActive' in column))
      ? { ...column, isActive: isActiveOverride ?? true }
      : column
  )))
}

function boardStatusesResponse(overrides: unknown[] = [
  {
    id: 'status-open',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    name: 'Open',
    version: 1,
    isActive: true,
  },
  {
    id: 'status-progress',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    name: 'In Progress',
    version: 1,
    isActive: true,
  },
], isActiveOverride?: boolean) {
  return jsonResponse(overrides.map((status) => (
    status !== null
      && typeof status === 'object'
      && !Array.isArray(status)
      && (isActiveOverride !== undefined || !('isActive' in status))
      ? { ...status, isActive: isActiveOverride ?? true }
      : status
  )))
}

function boardTasksResponse(overrides: unknown[] = [
  {
    id: 'task-one',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    columnId: 'column-todo',
    statusId: 'status-open',
    title: 'Draft launch plan',
    assigneeUserId: 'owner-user',
    assigneeDisplayName: 'Ada Owner',
    assigneeUserName: 'ada-owner',
    order: 1,
    dueDate: '2026-05-15T00:00:00Z',
    version: 3,
    isActive: true,
  },
]) {
  return jsonResponse(overrides)
}

function boardTaskDetailsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    id: 'task-one',
    boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    columnId: 'column-todo',
    statusId: 'status-open',
    title: 'Draft launch plan',
    description: 'Coordinate the complete launch plan across product and operations.',
    assigneeUserId: 'owner-user',
    assigneeDisplayName: 'Ada Owner',
    assigneeUserName: 'ada-owner',
    order: 1,
    dueDate: '2026-05-15T00:00:00Z',
    createdAt: '2026-05-01T00:00:00Z',
    updatedAt: '2026-05-10T00:00:00Z',
    version: 3,
    isActive: true,
    ...overrides,
  })
}

function availableProjectUsersResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        id: 'grace-user',
        displayName: 'Grace Hopper',
        email: 'grace@example.com',
      },
      {
        id: 'alan-user',
        displayName: 'Alan Turing',
        email: 'alan@example.com',
      },
    ],
    page: 1,
    pageSize: 8,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function ownershipCandidatesResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        id: 'grace-user',
        displayName: 'Grace Hopper',
        email: 'grace@example.com',
      },
      {
        id: 'alan-user',
        displayName: 'Alan Turing',
        email: 'alan@example.com',
      },
    ],
    page: 1,
    pageSize: 5,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function adminUsersResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        userId: 'ada-user',
        email: 'ada@example.com',
        userName: 'ada',
        displayName: 'Ada Lovelace',
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-05-01T00:00:00Z',
        deactivatedAt: null,
        isActive: true,
        ownedProjectCount: 3,
        activeOwnedProjectCount: 2,
        inactiveOwnedProjectCount: 1,
        activeMembershipCount: 4,
        inactiveMembershipCount: 1,
        deactivatedProjectsCount: 2,
      },
      {
        userId: 'alan-user',
        email: 'alan@example.com',
        userName: 'alan',
        displayName: 'Alan Turing',
        createdAt: '2026-01-02T00:00:00Z',
        updatedAt: '2026-05-02T00:00:00Z',
        deactivatedAt: '2026-05-02T00:00:00Z',
        isActive: false,
        ownedProjectCount: 1,
        activeOwnedProjectCount: 0,
        inactiveOwnedProjectCount: 1,
        activeMembershipCount: 0,
        inactiveMembershipCount: 2,
        deactivatedProjectsCount: 2,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function adminUserLookupResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        id: 'ada-user',
        email: 'ada@example.com',
        displayName: 'Ada Lovelace',
      },
      {
        id: 'alan-user',
        email: 'alan@example.com',
        displayName: 'Alan Turing',
      },
    ],
    page: 1,
    pageSize: 10,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function adminProjectStatisticsResponse() {
  return jsonResponse({ totalProjects: 8, activeProjects: 6, inactiveProjects: 2 })
}

function adminHistoryResponse(
  range = 'CurrentYear',
  periods = [{ periodStart: '2026-01-01', count: 5 }, { periodStart: '2026-02-01', count: 0 }],
) {
  return jsonResponse({ range, calculatedAtUtc: '2026-01-30T12:00:00Z', periods })
}

function adminProjectHistoryResponse() {
  return adminHistoryResponse('CurrentYear', [{ periodStart: '2026-01-01', count: 3 }, { periodStart: '2026-02-01', count: 0 }])
}

function openChartDataDrawer(chart: HTMLElement, trigger: HTMLElement) {
  const dialog = chart.querySelector('dialog')!
  // JSDOM does not implement the native dialog methods.
  Object.assign(dialog, {
    showModal() {
      dialog.setAttribute('open', '')
    },
    close() {
      dialog.removeAttribute('open')
    },
  })
  fireEvent.click(trigger)
  return within(chart).getByRole('dialog')
}

function adminProjectsResponse(overrides: Record<string, unknown> = {}) {
  return jsonResponse({
    items: [
      {
        projectId: '11111111-1111-1111-1111-111111111111',
        projectName: 'Launch Roadmap',
        description: 'Coordinate the launch milestones.',
        ownerId: 'owner-user',
        ownerEmail: 'ada@example.com',
        ownerUserName: 'ada-owner',
        ownerDisplayName: 'Ada Owner',
        isActive: true,
        ownerIsActive: true,
        startDate: '2026-05-01T00:00:00Z',
        endDate: null,
        createdAt: '2026-04-01T00:00:00Z',
        updatedAt: '2026-05-10T00:00:00Z',
        deactivatedAt: null,
        boardCount: 3,
        memberCount: 2,
        activeMemberCount: 2,
      },
      {
        projectId: '22222222-2222-2222-2222-222222222222',
        projectName: 'Archived Migration',
        description: 'Closed migration project.',
        ownerId: 'inactive-owner',
        ownerEmail: 'inactive@example.com',
        ownerUserName: 'inactive-owner',
        ownerDisplayName: 'Inactive Owner',
        isActive: false,
        ownerIsActive: false,
        startDate: null,
        endDate: '2026-04-20T00:00:00Z',
        createdAt: '2026-03-01T00:00:00Z',
        updatedAt: '2026-04-20T00:00:00Z',
        deactivatedAt: '2026-04-21T00:00:00Z',
        boardCount: 1,
        memberCount: 1,
        activeMemberCount: 1,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    ...overrides,
  })
}

function adminProjectsResponseProject(overrides: Record<string, unknown> = {}) {
  return {
    projectId: '11111111-1111-1111-1111-111111111111',
    projectName: 'Launch Roadmap',
    description: 'Coordinate the launch milestones.',
    ownerId: 'owner-user',
    ownerEmail: 'ada@example.com',
    ownerUserName: 'ada-owner',
    ownerDisplayName: 'Ada Owner',
    isActive: true,
    ownerIsActive: true,
    startDate: '2026-05-01T00:00:00Z',
    endDate: null,
    createdAt: '2026-04-01T00:00:00Z',
    updatedAt: '2026-05-10T00:00:00Z',
    deactivatedAt: null,
    boardCount: 3,
    memberCount: 2,
    activeMemberCount: 2,
    ...overrides,
  }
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

function mockAdminDashboardNavigationRequests({ isAdmin = true, signIn = false } = {}) {
  const fetcher = vi.fn<typeof fetch>(async input => {
    const path = new URL(String(input)).pathname
    if (path === '/api/auth/refresh' && signIn) return jsonResponse({}, { status: 401 })
    if (path === '/api/auth/refresh' || path === '/api/auth/login') {
      return jsonResponse({ token: jwtWithClaims({ role: isAdmin ? 'Admin' : 'User' }), expiresAt: '2099-01-01T00:00:00Z' })
    }
    if (path === '/api/me') return profileResponse()
    if (path === '/api/me/dashboard/statistics') {
      return jsonResponse({ totalProjects: 1, ownedProjects: 1, assignedTasks: 0, completedTasks: 0 })
    }
    if (path === '/api/me/dashboard/tasks') return jsonResponse([])
    if (path === '/api/me/dashboard/projects') return jsonResponse([])
    if (path === '/api/me/dashboard/projects/lookup') return jsonResponse({ items: [], page: 1, totalPages: 0, totalCount: 0 })
    if (path === '/api/me/dashboard/tasks/completion-history') return adminHistoryResponse()
    if (path === '/api/projects') return projectsResponse()
    if (path === '/api/admin/users') return adminUsersResponse()
    if (path === '/api/admin/projects') return adminProjectsResponse()
    if (path === '/api/admin/users/statistics') {
      return jsonResponse({ totalUsers: 3, activeUsers: 2, deactivatedUsers: 1 })
    }
    if (path === '/api/admin/projects/statistics') return adminProjectStatisticsResponse()
    if (path === '/api/admin/users/registration-history') return adminHistoryResponse()
    if (path === '/api/admin/projects/creation-history') return adminProjectHistoryResponse()
    throw new Error(`Unexpected request: ${path}`)
  })
  vi.stubGlobal('fetch', fetcher)
}

describe('KanbanCore routing', () => {
  it.each([true, false])('opens the User Dashboard from root (administrator: %s)', async isAdmin => {
    mockAdminDashboardNavigationRequests({ isAdmin })
    renderRouteWithPathProbe('/')

    expect(await screen.findByRole('region', { name: 'User Dashboard' })).toBeVisible()
    expect(screen.getByLabelText('Current path').textContent).toBe('/dashboard')
    expect(screen.queryByRole('navigation', { name: 'Dashboard switcher' })).not.toBeInTheDocument()
    if (!isAdmin) expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
  })

  it.each([true, false])('opens the User Dashboard after sign-in (administrator: %s)', async isAdmin => {
    mockAdminDashboardNavigationRequests({ isAdmin, signIn: true })
    renderRouteWithPathProbe('/login')
    fireEvent.change(await screen.findByLabelText(/email or username/i), { target: { value: 'kanban-user' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'Password123!' } })
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }))

    expect(await screen.findByRole('region', { name: 'User Dashboard' })).toBeVisible()
    expect(screen.getByLabelText('Current path').textContent).toBe('/dashboard')
  })

  it.each([
    ['Task is inactive.', 'columns'],
    ['Column is inactive.', 'columns'],
    ['Status is inactive.', 'statuses'],
  ] as const)('classifies inactive task-form conflict %s for %s recovery', (message, expectedRecovery) => {
    expect(getTaskMutationRecovery(new ApiError({
      status: 409,
      statusText: 'Conflict',
      message,
    }))).toBe(expectedRecovery)
  })

  beforeEach(() => {
    realtime.invalidate = undefined
    clearAuthSession()
    window.localStorage.removeItem('kanban-core-password-change-sign-out')
    vi.unstubAllGlobals()
    mockUnauthenticatedRefresh()
  })

  afterEach(() => {
    clearAuthSession()
    window.localStorage.removeItem('kanban-core-password-change-sign-out')
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('/login renders the Login page', async () => {
    renderRoute('/login')

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /verify your email/i })).not.toBeInTheDocument()
  })

  it('/profile sends verification for its stored email and refreshes verified status on return', async () => {
    let confirmed = false
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/me/email-verification')) return jsonResponse({ message: 'If your email needs verification, a verification email will be sent.' }, { status: 202 })
      return profileResponse({ emailConfirmed: confirmed })
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/profile')
    expect(await screen.findByRole('button', { name: 'Verify email' })).toBeInTheDocument()
    expect(screen.getByText('Confirm that this email address belongs to you.')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Verify email' }))
    expect(await screen.findByRole('status')).toHaveTextContent('A verification email has been sent. Check your inbox.')
    expect(screen.getByRole('button', { name: 'Resend verification' })).toBeInTheDocument()
    const verificationCall = fetcher.mock.calls.find(([input]) => String(input).endsWith('/me/email-verification'))
    expect(verificationCall?.[1]?.method).toBe('POST')
    expect(verificationCall?.[1]?.body).toBeUndefined()
    const editDialog = await openEditProfileModal()
    expect(within(editDialog).queryByLabelText('Email')).not.toBeInTheDocument()
    expect(within(editDialog).queryByRole('button', { name: /verify email|resend verification/i })).not.toBeInTheDocument()
    expect(within(editDialog).queryByText('A verification email has been sent. Check your inbox.')).not.toBeInTheDocument()
    fireEvent.click(within(editDialog).getByRole('button', { name: /cancel/i }))
    confirmed = true
    fireEvent(window, new Event('focus'))
    expect(await screen.findByRole('img', { name: 'Email verified' })).toBeInTheDocument()
    expect(screen.queryByText('Confirm that this email address belongs to you.')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Resend verification' })).not.toBeInTheDocument()
  })

  it('/profile can verify and resend for an email without a dotted domain', async () => {
    let verificationRequests = 0
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async input => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/me/email-verification')) {
        verificationRequests += 1
        return verificationRequests === 1
          ? jsonResponse({ message: 'If your email needs verification, a verification email will be sent.' }, { status: 202 })
          : jsonResponse({ error: 'Please try again later.' }, { status: 429 })
      }
      return profileResponse({ email: 'user@localhost', emailConfirmed: false })
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/profile')
    fireEvent.click(await screen.findByRole('button', { name: 'Verify email' }))
    expect(await screen.findByRole('status')).toHaveTextContent('A verification email has been sent.')
    fireEvent.click(screen.getByRole('button', { name: 'Resend verification' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Please try again later.')
    expect(verificationRequests).toBe(2)
  })

  it.each([null, '', '   '])('/profile hides verification when no email is stored: %s', async email => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockImplementation(async input =>
      String(input).endsWith('/auth/refresh')
        ? jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
        : profileResponse({ email, emailConfirmed: false }),
    ))
    renderRoute('/profile')
    await screen.findByRole('button', { name: 'Change email' })
    expect(screen.queryByRole('button', { name: 'Verify email' })).not.toBeInTheDocument()
  })

  it('/login does not render the authenticated navigation placeholder', () => {
    renderRoute('/login')

    expect(
      screen.queryByRole('navigation', { name: /primary navigation/i }),
    ).not.toBeInTheDocument()
  })

  it('requires login for verification and preserves its link parameters after login', async () => {
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ error: 'Unauthorized' }, { status: 401 })
      if (url.endsWith('/auth/login')) return jsonResponse({ token: 'signed-in-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/auth/confirm-email')) return new Response(null, { status: 204 })
      return profileResponse()
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/verify-email#userId=user&token=a%2Bb%2Fc%3D')
    expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Confirm email' })).not.toBeInTheDocument()
    fireEvent.change(screen.getByLabelText('Email or username'), { target: { value: 'user@example.com' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'Password123!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Confirm email' }))
    expect(await screen.findByRole('status')).toHaveTextContent('Your email address is verified')
    const confirmation = fetcher.mock.calls.find(([input]) => String(input).endsWith('/auth/confirm-email'))
    expect(new URL(String(confirmation?.[0]), 'https://app.example.test').pathname).toBe('/api/auth/confirm-email')
    expect(JSON.parse(confirmation?.[1]?.body as string)).toEqual({ userId: 'user', token: 'a+b/c=' })
    expect(new Headers(confirmation?.[1]?.headers).get('authorization')).toBe('Bearer signed-in-token')
  })

  it.each([true, false])('/profile changes email only after correct password confirmation: %s', async (correctPassword) => {
    let email = 'user@example.com'
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input, options) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/me/change-email')) {
        expect(JSON.parse(options?.body as string)).toEqual({ email: 'changed@example.test', currentPassword: 'entered-password', concurrencyStamp: 'stamp' })
        if (!correctPassword) return jsonResponse({ error: 'Current password is incorrect.' }, { status: 400 })
        email = 'changed@example.test'
        return new Response(null, { status: 204 })
      }
      return profileResponse({ email, emailConfirmed: email === 'user@example.com' })
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/profile')
    fireEvent.click(await screen.findByRole('button', { name: 'Change email' }))
    const dialog = screen.getByRole('dialog', { name: 'Change email' })
    fireEvent.change(within(dialog).getByLabelText('New email'), { target: { value: 'changed@example.test' } })
    fireEvent.change(within(dialog).getByLabelText('Current password'), { target: { value: 'entered-password' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Update email' }))
    if (correctPassword) {
      await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Change email' })).not.toBeInTheDocument())
      expect(await screen.findByText('changed@example.test')).toBeInTheDocument()
      expect(screen.getByText('Unverified')).toBeInTheDocument()
    } else {
      expect(await within(dialog).findByRole('alert')).toHaveTextContent('Current password is incorrect.')
      expect(screen.getByText('user@example.com')).toBeInTheDocument()
      expect(within(dialog).getByLabelText('Current password')).toHaveValue('')
    }
  })

  it('/profile retries an email change with the refreshed stamp after a conflict', async () => {
    let stamp = 'stamp'
    let email = 'user@example.com'
    const attempts: unknown[] = []
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input, options) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/me/change-email')) {
        attempts.push(JSON.parse(options?.body as string))
        if (attempts.length === 1) {
          stamp = 'refreshed-stamp'
          return jsonResponse({ error: 'User was modified by another request.' }, { status: 409 })
        }
        email = 'changed@example.test'
        return new Response(null, { status: 204 })
      }
      return profileResponse({ email, concurrencyStamp: stamp })
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/profile')
    fireEvent.click(await screen.findByRole('button', { name: 'Change email' }))
    const dialog = screen.getByRole('dialog', { name: 'Change email' })
    fireEvent.change(within(dialog).getByLabelText('New email'), { target: { value: 'changed@example.test' } })
    fireEvent.change(within(dialog).getByLabelText('Current password'), { target: { value: 'first-password' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Update email' }))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('User was modified by another request.')
    expect(within(dialog).getByLabelText('New email')).toHaveValue('changed@example.test')
    expect(within(dialog).getByLabelText('Current password')).toHaveValue('')
    fireEvent.change(within(dialog).getByLabelText('Current password'), { target: { value: 'retry-password' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Update email' }))
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Change email' })).not.toBeInTheDocument())
    expect(attempts).toEqual([
      { email: 'changed@example.test', currentPassword: 'first-password', concurrencyStamp: 'stamp' },
      { email: 'changed@example.test', currentPassword: 'retry-password', concurrencyStamp: 'refreshed-stamp' },
    ])
    expect(await screen.findByText('changed@example.test')).toBeInTheDocument()
  })

  it('/profile ignores a delayed verification refresh after changing email', async () => {
    let profileRequests = 0
    let resolveVerificationRefresh!: (response: Response) => void
    const delayedRefresh = new Promise<Response>(resolve => { resolveVerificationRefresh = resolve })
    let email = 'user@example.com'
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async input => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (url.endsWith('/me/change-email')) {
        email = 'changed@example.test'
        return new Response(null, { status: 204 })
      }
      profileRequests += 1
      if (profileRequests === 2) return delayedRefresh
      return profileResponse({ email, emailConfirmed: false, concurrencyStamp: email === 'user@example.com' ? 'stamp' : 'new-stamp' })
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/profile?refreshVerification=1')
    fireEvent.click(await screen.findByRole('button', { name: 'Change email' }))
    await waitFor(() => expect(profileRequests).toBe(2))
    const dialog = screen.getByRole('dialog', { name: 'Change email' })
    fireEvent.change(within(dialog).getByLabelText('New email'), { target: { value: 'changed@example.test' } })
    fireEvent.change(within(dialog).getByLabelText('Current password'), { target: { value: 'entered-password' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Update email' }))
    expect(await screen.findByText('changed@example.test')).toBeInTheDocument()
    await act(async () => {
      resolveVerificationRefresh(profileResponse({ email: 'user@example.com', emailConfirmed: true, concurrencyStamp: 'stamp' }))
    })
    expect(screen.getByText('changed@example.test')).toBeInTheDocument()
    expect(screen.getByText('Unverified')).toBeInTheDocument()
    expect(screen.queryByText('user@example.com')).not.toBeInTheDocument()
  })

  it.each(['focus', 'verification'])('/profile preserves unsaved edits during a delayed %s refresh', async refreshSource => {
    let profileRequests = 0
    let resolveRefresh!: (response: Response) => void
    const delayedRefresh = new Promise<Response>(resolve => { resolveRefresh = resolve })
    let submittedProfile: unknown
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input, options) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (options?.method === 'PUT') {
        submittedProfile = JSON.parse(options.body as string)
        return new Response(null, { status: 204 })
      }
      profileRequests += 1
      if (profileRequests === 2) return delayedRefresh
      return profileResponse({ emailConfirmed: false })
    })
    vi.stubGlobal('fetch', fetcher)
    // Flush authentication and the focus-listener effect before dispatching focus.
    await act(async () => {
      renderRoute(refreshSource === 'verification' ? '/profile?refreshVerification=1' : '/profile')
    })
    await screen.findByRole('button', { name: 'Edit Profile' })
    if (refreshSource === 'focus') fireEvent(window, new Event('focus'))
    await waitFor(() => expect(profileRequests).toBe(2))
    const dialog = await openEditProfileModal()
    fireEvent.change(within(dialog).getByLabelText(/display name/i), { target: { value: 'Unsaved display name' } })
    await act(async () => {
      resolveRefresh(profileResponse({ displayName: 'Server display name', emailConfirmed: true, concurrencyStamp: 'new-stamp' }))
    })
    expect(within(dialog).getByLabelText(/display name/i)).toHaveValue('Unsaved display name')
    expect(screen.getByRole('img', { name: 'Email verified' })).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /save/i }))
    await waitFor(() => expect(submittedProfile).toEqual({
      userName: 'kanban-user', displayName: 'Unsaved display name', phoneNumber: '+15551234567', concurrencyStamp: 'stamp',
    }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it.each(['focus', 'verification'])('/profile ignores a delayed %s refresh after saving edits', async refreshSource => {
    let profileRequests = 0
    let resolveRefresh!: (response: Response) => void
    const delayedRefresh = new Promise<Response>(resolve => { resolveRefresh = resolve })
    let saved = false
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async (input, options) => {
      if (String(input).endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00Z' })
      if (options?.method === 'PUT') {
        saved = true
        return new Response(null, { status: 204 })
      }
      profileRequests += 1
      if (profileRequests === 2) return delayedRefresh
      return profileResponse({ displayName: saved ? 'Saved display name' : 'Kanban User', concurrencyStamp: saved ? 'saved-stamp' : 'stamp' })
    })
    vi.stubGlobal('fetch', fetcher)
    // Flush authentication and the focus-listener effect before dispatching focus.
    await act(async () => {
      renderRoute(refreshSource === 'verification' ? '/profile?refreshVerification=1' : '/profile')
    })
    await screen.findByRole('button', { name: 'Edit Profile' })
    if (refreshSource === 'focus') fireEvent(window, new Event('focus'))
    await waitFor(() => expect(profileRequests).toBe(2))
    const dialog = await openEditProfileModal()
    fireEvent.change(within(dialog).getByLabelText(/display name/i), { target: { value: 'Saved display name' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /save/i }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(screen.getAllByText('Saved display name').length).toBeGreaterThan(0)
    await act(async () => { resolveRefresh(profileResponse()) })
    expect(screen.getAllByText('Saved display name').length).toBeGreaterThan(0)
    const reopenedDialog = await openEditProfileModal()
    expect(within(reopenedDialog).getByLabelText(/display name/i)).toHaveValue('Saved display name')
    fireEvent.click(within(reopenedDialog).getByRole('button', { name: /cancel/i }))
    fireEvent.click(screen.getByRole('button', { name: 'Change email' }))
    const emailDialog = screen.getByRole('dialog', { name: 'Change email' })
    fireEvent.change(within(emailDialog).getByLabelText('New email'), { target: { value: 'next@example.test' } })
    fireEvent.change(within(emailDialog).getByLabelText('Current password'), { target: { value: 'entered-password' } })
    fireEvent.click(within(emailDialog).getByRole('button', { name: 'Update email' }))
    await waitFor(() => {
      const changeEmailCall = fetcher.mock.calls.find(([input]) => String(input).endsWith('/me/change-email'))
      expect(JSON.parse(changeEmailCall?.[1]?.body as string).concurrencyStamp).toBe('saved-stamp')
    })
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('/register renders the Register page', async () => {
    renderRoute('/register')

    expect(
      await screen.findByRole('heading', { name: /create your account/i }),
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
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    const { container } = renderRoute('/profile')

    expect(
      await screen.findByRole('heading', { name: /^profile$/i }),
    ).toBeInTheDocument()
    expect(container.querySelector('.authenticated-layout')).toBeInTheDocument()
    expect(container.querySelector('.layout-content')).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/refresh',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
  })

  it('/profile opens signed-in account history from the action rail', async () => {
    const fetcher = vi.fn<typeof fetch>(async input => {
      const path = new URL(String(input)).pathname
      if (path === '/api/auth/refresh') {
        return jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }
      if (path === '/api/me') return profileResponse()
      if (path === '/api/me/activities') return jsonResponse({ items: [], hasMore: false, nextCursor: null })
      throw new Error(`Unexpected request: ${path}`)
    })
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    expect(
      await screen.findByRole('navigation', { name: /primary navigation/i }),
    ).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /open profile/i })).toHaveAttribute(
      'href',
      '/profile',
    )
    expect(screen.getByRole('link', { name: /projects/i })).toHaveAttribute(
      'href',
      '/projects',
    )
    expect(screen.queryByRole('link', { name: /^admin$/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('navigation', { name: /primary navigation/i }))
      .queryByText(/^boards$/i)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /sign out/i })).toBeInTheDocument()

    const actions = await screen.findByRole('navigation', { name: 'Profile actions' })
    const historyAction = within(actions).getByRole('button', { name: 'View account activity history' })
    const changeEmail = within(actions).getByRole('button', { name: 'Change email' })
    expect(changeEmail.nextElementSibling).toHaveClass('project-side-action-separator')
    expect(changeEmail.nextElementSibling?.nextElementSibling).toBe(historyAction)
    fireEvent.click(historyAction)
    const history = screen.getByRole('dialog', { name: 'Activity History' })
    expect(await within(history).findByText('No activity yet.')).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/me/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('opens the User Dashboard from primary navigation for regular users', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Member' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(jsonResponse({ totalProjects: 1, ownedProjects: 1, assignedTasks: 0, completedTasks: 0 }))
      .mockResolvedValueOnce(jsonResponse([]))
      .mockResolvedValueOnce(jsonResponse([]))
      .mockResolvedValueOnce(jsonResponse({ items: [], page: 1, totalPages: 0, totalCount: 0 }))
      .mockResolvedValueOnce(jsonResponse({ items: [], page: 1, totalPages: 0, totalCount: 0 }))
      .mockResolvedValueOnce(jsonResponse({ range: 'CurrentYear', periods: [{ periodStart: '2026-01-01', count: 0 }] }))
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/projects')

    const primaryNav = await screen.findByRole('navigation', { name: 'Primary navigation' })
    const dashboardLink = within(primaryNav).getByRole('link', { name: 'Dashboard' })
    expect(dashboardLink).toHaveAttribute('href', '/dashboard')
    expect(await screen.findByRole('button', { name: /launch roadmap/i }, { timeout: 3000 })).toBeInTheDocument()
    fireEvent.click(dashboardLink)

    const dashboard = await screen.findByRole('region', { name: 'User Dashboard' })
    expect(screen.getByLabelText('Current path')).toHaveTextContent('/dashboard')
    expect(dashboardLink).toHaveAttribute('aria-current', 'page')
    expect(within(dashboard).queryByRole('link', { name: 'Admin Dashboard' })).not.toBeInTheDocument()
    const sectionTitles = ['Personal Statistics', 'My Projects', 'My Assigned Tasks', 'Project Progress', 'Task Completion Timeline']
    for (const title of sectionTitles) {
      const section = within(dashboard).getByRole('region', { name: title })
      expect(within(section).getByRole('heading', { name: title, level: 2 })).toBeInTheDocument()
    }
    expect(await within(dashboard).findByRole('link', { name: 'Total Projects 1' })).toBeInTheDocument()
    expect(await within(dashboard).findByText('No assigned tasks match this filter.')).toBeInTheDocument()
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(9))
    const timeline = within(dashboard).getByRole('region', { name: 'Task Completion Timeline' })
    fetcher.mockResolvedValueOnce(jsonResponse({ range: 'Past5Years', periods: [{ periodStart: '2026-01-01', count: 0 }] }))
    fireEvent.change(within(timeline).getByRole('combobox', { name: 'Date range' }), { target: { value: 'Past5Years' } })
    expect(await within(timeline).findByText('Showing Past 5 Years (UTC)')).toBeVisible()
    expect(fetcher).toHaveBeenCalledTimes(10)
    expect(fetcher.mock.calls[9][0]).toBe('https://localhost:7195/api/me/dashboard/tasks/completion-history?range=Past5Years')
  })

  it.each([
    ['Total Projects 5', '/projects', 'all', ''],
    ['Owned Projects 0', '/projects?ownership=owned', 'owned', '&ownedByMe=true'],
  ])('opens Projects with the correct ownership filter from %s', async (name, path, ownership, apiFilter) => {
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = new URL(String(input))
      if (url.pathname === '/api/auth/refresh') {
        return jsonResponse({ token: jwtWithClaims({ role: 'Member' }), expiresAt: '2099-01-01T00:00:00Z' })
      }
      if (url.pathname === '/api/me') return profileResponse()
      if (url.pathname === '/api/me/dashboard/statistics') {
        return jsonResponse({ totalProjects: 5, ownedProjects: 0, assignedTasks: 18, completedTasks: 7 })
      }
      if (url.pathname === '/api/me/dashboard/tasks') return jsonResponse([])
      if (url.pathname === '/api/me/dashboard/projects') return jsonResponse([])
      if (url.pathname === '/api/projects') return projectsResponse()
      if (url.pathname === '/api/projects/11111111-1111-1111-1111-111111111111') return projectDetailsResponse()
      throw new Error(`Unexpected request: ${url}`)
    })
    vi.stubGlobal('fetch', fetcher)
    renderRouteWithPathProbe('/dashboard')

    const card = await screen.findByRole('link', { name })
    expect(card).toHaveAttribute('href', path)
    card.focus()
    expect(card).toHaveFocus()
    fireEvent.click(card)

    const ownershipFilter = await screen.findByRole('combobox', { name: 'Project ownership' })
    expect(ownershipFilter).toHaveValue(ownership)
    expect(screen.getByLabelText('Current path')).toHaveTextContent(path)
    const project = await screen.findByRole('button', { name: /launch roadmap/i }, { timeout: 3000 })
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects?page=1&pageSize=20${apiFilter}`,
      expect.objectContaining({ method: 'GET' }),
    )
    await act(async () => fireEvent.click(project))
    expect(screen.getByRole('dialog', { name: 'Launch Roadmap' })).toBeInTheDocument()
  })

  it('masks previous project results and keeps controls in place while changing ownership and retrying', async () => {
    const ownedProjects = Promise.withResolvers<Response>()
    const ownedProjectsRetry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Member' }),
        expiresAt: '2099-01-01T00:00:00Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse({ totalCount: 41, totalPages: 3 }))
      .mockResolvedValueOnce(projectsResponse({ page: 2, totalCount: 41, totalPages: 3 }))
      .mockReturnValueOnce(ownedProjects.promise)
      .mockReturnValueOnce(ownedProjectsRetry.promise)
    vi.stubGlobal('fetch', fetcher)
    renderRouteWithPathProbe('/projects')

    const project = await screen.findByRole('button', { name: /launch roadmap/i }, { timeout: 3000 })
    const pagination = screen.getByRole('navigation', { name: 'Project pagination' })
    const next = within(pagination).getByRole('button', { name: 'Next' })
    next.focus()
    fireEvent.click(next)
    expect(next).toHaveFocus()
    expect(await within(pagination).findByText('Page 2 of 3 - 41 projects')).toBeVisible()

    const ownership = screen.getByRole('combobox', { name: 'Project ownership' })
    ownership.focus()
    fireEvent.change(ownership, { target: { value: 'owned' } })
    expect(ownership).toHaveFocus()
    expect(screen.getByLabelText('Current path')).toHaveTextContent('/projects?ownership=owned')
    expect(screen.getByText('Loading owned projects…')).toBeVisible()
    expect(project.closest('[data-placeholder]')).toHaveAttribute('inert')
    expect(screen.queryByRole('button', { name: /launch roadmap/i })).not.toBeInTheDocument()
    expect(within(pagination).getByText('Page 2 of 3 - 41 projects')).toHaveAttribute('aria-hidden', 'true')
    expect(pagination).toBeVisible()
    expect(next).toHaveAttribute('aria-disabled', 'true')
    fireEvent.click(next)
    await waitFor(() => expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/projects?page=1&pageSize=20&ownedByMe=true',
      expect.objectContaining({ method: 'GET' }),
    ))

    await act(async () => ownedProjects.resolve(jsonResponse({}, { status: 500 })))
    expect(project).not.toBeInTheDocument()
    const retry = within(screen.getByRole('alert')).getByRole('button', { name: 'Try again' })
    retry.focus()
    fireEvent.click(retry)
    expect(screen.getByRole('heading', { name: 'Projects', level: 1 })).toHaveFocus()
    expect(project).not.toBeInTheDocument()
    expect(pagination).toBeVisible()
    expect(screen.getByText('Loading owned projects…')).toBeVisible()

    await act(async () => ownedProjectsRetry.resolve(projectsResponse({
      items: [{ id: 'owned-roadmap', name: 'Owned Roadmap', description: '', isActive: true }],
      totalCount: 1,
    })))
    expect(screen.getByRole('button', { name: /owned roadmap/i })).toBeVisible()
    expect(project).not.toBeInTheDocument()
    expect(pagination).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledTimes(6)
  })

  it('masks retained project cards during pagination and opens drawers on the loaded page', async () => {
    const nextPage = Promise.withResolvers<Response>()
    const projectDetailsUrl = 'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Member' }),
        expiresAt: '2099-01-01T00:00:00Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse({ totalCount: 21, totalPages: 2 }))
      .mockReturnValueOnce(nextPage.promise)
      .mockResolvedValueOnce(projectsResponse({ totalCount: 21, totalPages: 2 }))
      .mockResolvedValueOnce(projectDetailsResponse())
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects')

    const card = await screen.findByRole('button', { name: /launch roadmap/i }, { timeout: 3000 })
    fireEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('Loading all projects…')).toBeVisible()
    expect(card.closest('[data-placeholder]')).toHaveAttribute('inert')
    expect(screen.queryByRole('button', { name: /launch roadmap/i })).not.toBeInTheDocument()
    fireEvent.click(card)
    expect(screen.queryByRole('dialog', { name: 'Launch Roadmap' })).not.toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(projectDetailsUrl, expect.anything())

    await act(async () => nextPage.resolve(projectsResponse({
      page: 2,
      totalCount: 21,
      totalPages: 2,
      items: [{ id: 'page-two-project', name: 'Page Two Roadmap', description: '', isActive: true }],
    })))
    expect(screen.getByRole('button', { name: /page two roadmap/i })).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Previous' }))
    const returnedCard = await screen.findByRole('button', { name: /launch roadmap/i })
    expect(returnedCard).toBeVisible()
    expect(screen.queryByRole('dialog', { name: 'Launch Roadmap' })).not.toBeInTheDocument()

    fireEvent.click(returnedCard)
    expect(await screen.findByRole('dialog', { name: 'Launch Roadmap' })).toBeVisible()
    expect(fetcher).toHaveBeenLastCalledWith(projectDetailsUrl, expect.objectContaining({ method: 'GET' }))
  })

  it.each([true, false])('opens the existing overview from an isActive=%s dashboard project', async isActive => {
    const requests: string[] = []
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const path = new URL(String(input)).pathname
      requests.push(path)
      if (path === '/api/auth/refresh') return jsonResponse({ token: jwtWithClaims({ role: 'Member' }), expiresAt: '2099-01-01T00:00:00Z' })
      if (path === '/api/me') return profileResponse()
      if (path === '/api/me/dashboard/statistics') return jsonResponse({ totalProjects: 1, ownedProjects: 0, assignedTasks: 0, completedTasks: 0 })
      if (path === '/api/me/dashboard/tasks') return jsonResponse([])
      if (path === '/api/me/dashboard/projects') return jsonResponse([{
        projectId: 'preview-project', name: 'Launch Roadmap', isActive,
        owner: { userId: 'owner-user', displayName: 'Ada Owner', userName: 'ada', email: 'ada@example.com' },
      }])
      if (path === '/api/projects/preview-project') return projectDetailsResponse({ isActive })
      if (path === '/api/projects/preview-project/boards/project-list') return projectBoardsResponse()
      if (path === '/api/projects/preview-project/members') return projectMembersResponse()
      throw new Error(`Unexpected request: ${path}`)
    }))
    renderRouteWithPathProbe('/dashboard')
    const section = await screen.findByRole('region', { name: 'My Projects' })
    const card = await within(section).findByRole('row', { name: `Open project Launch Roadmap, ${isActive ? 'Active' : 'Inactive'}` })
    expect(requests.some(path => path.startsWith('/api/projects/'))).toBe(false)
    fireEvent.click(card)
    expect(await screen.findByRole('heading', { name: 'Launch Roadmap', level: 1 })).toBeVisible()
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects\/preview-project$/)
    if (isActive) {
      expect(await screen.findByRole('button', { name: /Delivery Board/ })).toBeVisible()
    } else {
      expect(screen.queryByText('Delivery Board')).not.toBeInTheDocument()
      expect(requests).not.toContain('/api/projects/preview-project/boards/project-list')
      expect(requests).not.toContain('/api/projects/preview-project/members')
    }
  })

  it('creates a project from the dashboard empty state using the existing workflow', async () => {
    const fetcher = vi.fn<typeof fetch>(async (input, init) => {
      const path = new URL(String(input)).pathname
      if (path === '/api/auth/refresh') return jsonResponse({ token: jwtWithClaims({ role: 'Member' }), expiresAt: '2099-01-01T00:00:00Z' })
      if (path === '/api/me') return profileResponse()
      if (path === '/api/me/dashboard/statistics') return jsonResponse({ totalProjects: 0, ownedProjects: 0, assignedTasks: 0, completedTasks: 0 })
      if (path === '/api/me/dashboard/tasks' || path === '/api/me/dashboard/projects') return jsonResponse([])
      if (path === '/api/projects' && init?.method === 'POST') return jsonResponse({ id: 'created-project', name: 'New Project', description: 'New description' }, { status: 201 })
      if (path === '/api/projects/created-project') return projectDetailsResponse({ name: 'New Project', isOwner: true })
      if (path === '/api/projects/created-project/boards/project-list') return projectBoardsResponse({ items: [], totalCount: 0 })
      if (path === '/api/projects/created-project/members') return projectMembersResponse()
      throw new Error(`Unexpected request: ${path}`)
    })
    vi.stubGlobal('fetch', fetcher)
    renderRouteWithPathProbe('/dashboard')
    fireEvent.click(await screen.findByRole('button', { name: 'Create Project' }))
    const modal = screen.getByRole('dialog', { name: 'Create project' })
    fireEvent.change(within(modal).getByLabelText('Project name'), { target: { value: 'New Project' } })
    fireEvent.change(within(modal).getByLabelText('Project description'), { target: { value: 'New description' } })
    fireEvent.click(within(modal).getByRole('button', { name: 'Create project' }))
    expect(await screen.findByRole('heading', { name: 'New Project', level: 1 })).toBeVisible()
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects\/created-project$/)
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/projects', expect.objectContaining({
      method: 'POST', body: JSON.stringify({ name: 'New Project', description: 'New description', startDate: null, endDate: null }),
    }))
  })

  it('loads the selected task preview from either card without leaving the dashboard', async () => {
    const completedTasks = Promise.withResolvers<Response>()
    const requests: string[] = []
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = new URL(String(input))
      requests.push(url.pathname + url.search)
      if (url.pathname === '/api/projects' || url.pathname === '/api/me/dashboard/projects/lookup') return jsonResponse({ items: [], page: 1, totalPages: 0, totalCount: 0 })
      if (url.pathname === '/api/me/dashboard/projects') return jsonResponse([])
      if (url.pathname === '/api/auth/refresh') {
        return jsonResponse({ token: jwtWithClaims({ role: 'Member' }), expiresAt: '2099-01-01T00:00:00Z' })
      }
      if (url.pathname === '/api/me') return profileResponse()
      if (url.pathname === '/api/me/dashboard/statistics') {
        return jsonResponse({ totalProjects: 0, ownedProjects: 0, assignedTasks: 15, completedTasks: 4 })
      }
      if (url.pathname === '/api/me/dashboard/tasks') {
        const outcome = url.searchParams.get('outcome')
        if (outcome === 'completed') return completedTasks.promise
        const size = outcome === 'all' ? 10 : 1
        return jsonResponse(Array.from({ length: size }, (_, index) => ({
          taskId: `task-${index}`,
          projectId: 'project-roadmap',
          boardId: 'board-planning',
          statusId: 'status-in-progress',
          title: `${outcome} task ${index + 1}`,
          projectName: 'Launch Roadmap',
          boardName: 'Planning',
          statusName: 'In Progress',
          outcome: 'None',
          dueDate: '2026-12-15T00:00:00Z',
          updatedAt: '2026-11-18T00:00:00Z',
        })))
      }
      throw new Error(`Unexpected request: ${url}`)
    })
    vi.stubGlobal('fetch', fetcher)
    renderRouteWithPathProbe('/dashboard')

    const tasks = await screen.findByRole('region', { name: 'My Assigned Tasks' })
    const heading = within(tasks).getByRole('heading', { name: 'My Assigned Tasks' })
    const scrollIntoView = vi.fn()
    Object.defineProperty(heading, 'scrollIntoView', { value: scrollIntoView })
    const filter = within(tasks).getByRole('combobox', { name: 'Task outcome' })
    expect(filter).toHaveValue('unfinished')
    expect(await within(tasks).findByText('unfinished task 1')).toBeVisible()

    const completed = await screen.findByRole('button', { name: /^Completed Tasks 4/ })
    completed.focus()
    expect(completed).toHaveFocus()
    fireEvent.click(completed)
    expect(filter).toHaveValue('completed')
    expect(heading).toHaveFocus()
    expect(scrollIntoView).toHaveBeenCalledTimes(1)
    expect(within(tasks).queryByText('unfinished task 1')).not.toBeInTheDocument()
    expect(within(tasks).getByRole('status')).toHaveTextContent('Loading assigned tasks')
    await waitFor(() => expect(requests).toContain('/api/me/dashboard/tasks?outcome=completed'))

    fireEvent.click(screen.getByRole('button', { name: /^Assigned Tasks 15/ }))
    expect(filter).toHaveValue('all')
    expect(scrollIntoView).toHaveBeenCalledTimes(2)
    const table = await within(tasks).findByRole('table', { name: 'Assigned task preview' })
    await waitFor(() => expect(within(table).getAllByRole('row')).toHaveLength(11))
    await act(async () => completedTasks.resolve(jsonResponse([])))
    expect(within(table).getByText('all task 10')).toBeVisible()
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/dashboard$/)
    expect(requests.filter(request => request.startsWith('/api/me/dashboard/'))).toEqual([
      '/api/me/dashboard/statistics',
      '/api/me/dashboard/projects',
      '/api/me/dashboard/tasks?outcome=unfinished',
      '/api/me/dashboard/projects/lookup?page=1&pageSize=1&recentFirst=true',
      '/api/me/dashboard/projects/lookup?page=1&pageSize=20',
      '/api/me/dashboard/tasks/completion-history?range=CurrentYear',
      '/api/me/dashboard/tasks?outcome=completed',
      '/api/me/dashboard/tasks?outcome=all',
    ])
  })

  it('retries each dashboard section independently while preserving the selected task filter', async () => {
    const statisticsRetry = Promise.withResolvers<Response>()
    const tasksRetry = Promise.withResolvers<Response>()
    const reselectedTasks = Promise.withResolvers<Response>()
    let statisticsRequests = 0
    const taskFilters: string[] = []
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = new URL(String(input))
      if (url.pathname === '/api/me/dashboard/projects') return jsonResponse([])
      if (url.pathname === '/api/auth/refresh') {
        return jsonResponse({ token: jwtWithClaims({ role: 'Member' }), expiresAt: '2099-01-01T00:00:00Z' })
      }
      if (url.pathname === '/api/me') return profileResponse()
      if (url.pathname === '/api/me/dashboard/statistics') {
        statisticsRequests += 1
        return statisticsRequests === 1
          ? jsonResponse({ message: 'Internal service details' }, { status: 500 })
          : statisticsRetry.promise
      }
      if (url.pathname === '/api/me/dashboard/tasks') {
        const outcome = url.searchParams.get('outcome')!
        taskFilters.push(outcome)
        if (outcome === 'unfinished' || outcome === 'all') return jsonResponse([])
        if (taskFilters.length === 2) return jsonResponse({}, { status: 500 })
        return taskFilters.length === 3 ? tasksRetry.promise : reselectedTasks.promise
      }
      throw new Error(`Unexpected request: ${url}`)
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/dashboard')

    const statistics = await screen.findByRole('region', { name: 'Personal Statistics' })
    const tasks = screen.getByRole('region', { name: 'My Assigned Tasks' })
    const filter = within(tasks).getByRole('combobox', { name: 'Task outcome' })
    expect(await within(tasks).findByText('No assigned tasks match this filter.')).toBeVisible()
    const retryStatistics = await within(statistics).findByRole('button', { name: 'Try again' })
    expect(within(statistics).getByRole('alert')).not.toHaveTextContent('Internal service details')
    retryStatistics.focus()
    fireEvent.click(retryStatistics)
    expect(within(statistics).getByRole('heading', { name: 'Personal Statistics' })).toHaveFocus()
    expect(within(statistics).getByRole('status')).toHaveTextContent('Retrying')
    expect(taskFilters).toEqual(['unfinished'])

    fireEvent.change(filter, { target: { value: 'rejected' } })
    const retryTasks = await within(tasks).findByRole('button', { name: 'Try again' })
    await act(async () => statisticsRetry.resolve(jsonResponse({
      totalProjects: 0, ownedProjects: 0, assignedTasks: 0, completedTasks: 0,
    })))
    const card = within(statistics).getByRole('link', { name: 'Total Projects 0' })
    fireEvent.click(retryTasks)
    expect(within(tasks).getByRole('status')).toHaveTextContent('Retrying')
    expect(within(tasks).getByRole('combobox', { name: 'Task outcome' })).toBe(filter)
    expect(filter).toHaveValue('rejected')
    expect(card).toBeVisible()
    await act(async () => tasksRetry.resolve(jsonResponse([])))
    expect(within(tasks).getByText('No assigned tasks match this filter.')).toBeVisible()
    expect(statisticsRequests).toBe(2)
    expect(taskFilters).toEqual(['unfinished', 'rejected', 'rejected'])

    fireEvent.change(filter, { target: { value: 'all' } })
    await within(tasks).findByText('No assigned tasks match this filter.')
    fireEvent.change(filter, { target: { value: 'rejected' } })
    await waitFor(() => expect(taskFilters).toEqual(['unfinished', 'rejected', 'rejected', 'all', 'rejected']))
    expect(within(tasks).getByRole('status')).toHaveTextContent('Loading assigned tasks')
    expect(within(tasks).queryByRole('alert')).not.toBeInTheDocument()
    await act(async () => reselectedTasks.resolve(jsonResponse([])))
  })

  it('lets administrators switch dashboards using the primary Dashboard and Admin links', async () => {
    mockAdminDashboardNavigationRequests()

    renderRouteWithPathProbe('/projects')

    const primaryNav = await screen.findByRole('navigation', { name: 'Primary navigation' })
    const dashboardLink = within(primaryNav).getByRole('link', { name: 'Dashboard' })
    const adminLink = within(primaryNav).getByRole('link', { name: 'Admin' })
    expect(dashboardLink).toHaveAttribute('href', '/dashboard')
    expect(adminLink).toHaveAttribute('href', '/administration/dashboard')
    expect(await screen.findByRole('button', { name: /launch roadmap/i }, { timeout: 3000 })).toBeInTheDocument()
    fireEvent.click(dashboardLink)

    const userDashboard = await screen.findByRole('region', { name: 'User Dashboard' })
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/dashboard$/)
    expect(dashboardLink).toHaveAttribute('aria-current', 'page')
    expect(within(userDashboard).queryByRole('link', { name: 'Admin Dashboard' })).not.toBeInTheDocument()
    fireEvent.click(adminLink)

    const adminDashboard = await screen.findByRole('region', { name: 'Dashboard' })
    expect(await within(adminDashboard).findByRole('link', { name: 'Total Users 3' })).toBeInTheDocument()
    expect(screen.getByLabelText('Current path')).toHaveTextContent('/administration/dashboard')
    expect(dashboardLink).not.toHaveAttribute('aria-current')
    expect(adminLink).toHaveAttribute('aria-current', 'page')
    expect(within(adminDashboard).queryByRole('link', { name: 'User Dashboard' })).not.toBeInTheDocument()
    fireEvent.click(dashboardLink)

    expect(await screen.findByRole('region', { name: 'User Dashboard' })).toBeInTheDocument()
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/dashboard$/)
  })

  it('admin users can navigate from Users through Dashboard to Projects', async () => {
    mockAdminDashboardNavigationRequests()

    const { container } = renderRoute('/administration/users')

    expect(
      await screen.findByRole('heading', { name: /^users$/i }, { timeout: 3000 }),
    ).toBeInTheDocument()
    expect(container.querySelector('.admin-layout')).toBeInTheDocument()
    expect(
      screen.getByRole('navigation', { name: /admin navigation/i }),
    ).toBeInTheDocument()
    const primaryNav = screen.getByRole('navigation', { name: /primary navigation/i })
    const adminLink = within(primaryNav).getByRole('link', { name: 'Admin' })
    expect(adminLink).toHaveClass('active')
    expect(adminLink).toHaveAttribute('aria-current', 'location')
    const adminNav = screen.getByRole('navigation', { name: /admin navigation/i })
    const dashboardLink = within(adminNav).getByRole('link', { name: 'Dashboard' })
    expect(dashboardLink).toHaveAttribute('href', '/administration/dashboard')
    expect(within(primaryNav).getByRole('link', { name: /^projects$/i })).toHaveAttribute(
      'href',
      '/projects',
    )

    fireEvent.click(dashboardLink)
    expect(await screen.findByRole('heading', { name: 'Dashboard', level: 1 })).toBeInTheDocument()
    expect(dashboardLink).toHaveAttribute('aria-current', 'page')

    fireEvent.click(within(adminNav).getByRole('link', { name: 'Projects' }))
    expect(await screen.findByRole('heading', { name: 'Projects' })).toBeInTheDocument()
    expect(adminLink).toHaveClass('active')
    expect(adminLink).toHaveAttribute('aria-current', 'location')
  })

  it('loads user and project statistics when rendering the four dashboard sections', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/administration/dashboard')

    const dashboard = await screen.findByRole('region', { name: 'Dashboard' })
    expect(within(dashboard).getByText('Administrator')).toBeInTheDocument()
    expect(within(dashboard).getByText('Review user and project counts, registration trends, and project creation over time.')).toBeInTheDocument()
    for (const title of ['User Statistics', 'Project Statistics', 'User Registration History', 'Project Creation History']) {
      expect(within(dashboard).getByRole('heading', { name: title, level: 2 })).toBeInTheDocument()
    }
    const statistics = within(dashboard).getByRole('region', { name: 'User Statistics' })
    expect(await within(statistics).findByRole('link', { name: 'Total Users 12' })).toBeInTheDocument()
    expect(within(statistics).getByRole('link', { name: 'Active Users 9' })).toBeInTheDocument()
    expect(within(statistics).getByRole('link', { name: 'Deactivated Users 3' })).toBeInTheDocument()
    const projectStatistics = within(dashboard).getByRole('region', { name: 'Project Statistics' })
    expect(await within(projectStatistics).findByRole('link', { name: 'Total Projects 8' })).toBeInTheDocument()
    expect(within(projectStatistics).getByRole('link', { name: 'Active Projects 6' })).toBeInTheDocument()
    expect(within(projectStatistics).getByRole('link', { name: 'Inactive Projects 2' })).toBeInTheDocument()
    expect(screen.getByLabelText('Current path')).toHaveTextContent('/administration/dashboard')
    expect(fetcher.mock.calls.map(([url]) => new URL(String(url)).pathname))
      .toEqual([
        '/api/auth/refresh', '/api/me', '/api/admin/users/statistics',
        '/api/admin/projects/statistics', '/api/admin/users/registration-history', '/api/admin/projects/creation-history',
      ])
  })

  it('charts UTC registration counts and keeps the displayed range labeled until the latest request completes', async () => {
    const monthlyFormat = new Intl.DateTimeFormat(undefined, { month: 'long', year: 'numeric', timeZone: 'UTC' })
    const january = monthlyFormat.format(new Date('2026-01-01T00:00:00Z'))
    const february = monthlyFormat.format(new Date('2026-02-01T00:00:00Z'))
    const year = new Intl.DateTimeFormat(undefined, { year: 'numeric', timeZone: 'UTC' })
      .format(new Date('2025-01-01T00:00:00Z'))
    const day = new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })
      .format(new Date('2026-01-30T00:00:00Z'))
    const initial = Promise.withResolvers<Response>()
    const daily = Promise.withResolvers<Response>()
    const yearly = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockReturnValueOnce(initial.promise)
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockReturnValueOnce(daily.promise)
      .mockReturnValueOnce(yearly.promise)
      .mockResolvedValueOnce(adminHistoryResponse('Last30Days', [{ periodStart: '2026-01-30', count: 1 }]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const history = await screen.findByRole('region', { name: 'User Registration History' })
    const select = within(history).getByRole('combobox', { name: 'Date range' })
    const userCard = await screen.findByRole('link', { name: 'Total Users 12' })
    const projectCard = screen.getByRole('link', { name: 'Total Projects 8' })
    expect(select).toHaveValue('CurrentYear')
    const loadingStatus = within(history).getByRole('status', { name: 'Loading current year registration history' })
    expect(within(history).getByRole('heading', { name: 'User Registration History' }).parentElement).toContainElement(loadingStatus)
    expect(loadingStatus).toBeVisible()
    expect(history.querySelector('.admin-history-caption .loading-indicator')).not.toBeInTheDocument()
    expect(history.querySelector('.admin-history-skeleton')).toBeInTheDocument()

    await act(() => initial.resolve(adminHistoryResponse()))
    expect(loadingStatus).toBeInTheDocument()
    expect(loadingStatus).toHaveAttribute('aria-hidden', 'true')
    const dataButton = within(history).getByRole('button', { name: 'View Data' })
    const plot = history.querySelector('svg')
    const drawer = openChartDataDrawer(history, dataButton)
    const monthlyTable = within(drawer).getByRole('table', { name: 'Current Year user registrations (UTC)' })
    expect(within(monthlyTable).getByRole('row', { name: `${january} ${(5).toLocaleString()}` })).toBeInTheDocument()
    expect(within(monthlyTable).getByRole('row', { name: `${february} ${(0).toLocaleString()}` })).toBeInTheDocument()
    expect(history.querySelector('svg polyline')).toBeInTheDocument()
    expect(history.querySelector('svg rect title')?.textContent).toBe(`${january} · ${(5).toLocaleString()} registrations`)
    expect(history.querySelectorAll('svg rect title')[1]?.textContent).toBe(`${february} · ${(0).toLocaleString()} registrations`)

    fireEvent.click(within(drawer).getByRole('button', { name: 'Close chart data' }))
    select.focus()
    fireEvent.change(select, { target: { value: 'Last30Days' } })
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(7))
    expect(within(history).getByRole('status', { name: 'Loading last 30 days registration history' })).toBe(loadingStatus)
    expect(select).toHaveFocus()
    expect(within(history).getByText('Showing Current Year (UTC)')).toBeInTheDocument()
    expect(history.querySelector('.admin-history-skeleton-refresh')).toBeVisible()
    expect(history.querySelector('svg')).toBe(plot)
    expect(dataButton).toBeEnabled()
    fireEvent.change(select, { target: { value: 'Past5Years' } })
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(8))

    await act(() => yearly.resolve(adminHistoryResponse('Past5Years', [{ periodStart: '2025-01-01', count: 7 }])))
    fireEvent.click(dataButton)
    expect(within(drawer).getByRole('row', { name: `${year} ${(7).toLocaleString()}` })).toBeInTheDocument()
    expect(history.querySelector('svg rect title')?.textContent).toBe(`${year} · ${(7).toLocaleString()} registrations`)
    await act(() => daily.resolve(adminHistoryResponse('Last30Days', [{ periodStart: '2026-01-30', count: 99 }])))
    expect(within(drawer).getByRole('table', { name: 'Past 5 Years user registrations (UTC)' })).toBe(monthlyTable)
    expect(within(drawer).queryByText((99).toLocaleString())).not.toBeInTheDocument()

    fireEvent.click(within(drawer).getByRole('button', { name: 'Close chart data' }))
    fireEvent.change(select, { target: { value: 'Last30Days' } })
    fireEvent.click(dataButton)
    expect(await within(drawer).findByRole('row', { name: `${day} ${(1).toLocaleString()}` })).toBeInTheDocument()
    expect(history.querySelector('svg rect title')?.textContent).toBe(`${day} · ${(1).toLocaleString()} registration`)
    expect(screen.getByRole('link', { name: 'Total Users 12' })).toBe(userCard)
    expect(screen.getByRole('link', { name: 'Total Projects 8' })).toBe(projectCard)
    expect(fetcher.mock.calls.slice(6).map(([url]) => new URL(String(url)).pathname + new URL(String(url)).search))
      .toEqual(['Last30Days', 'Past5Years', 'Last30Days']
        .map(range => `/api/admin/users/registration-history?range=${range}`))
  })

  it('charts project creation counts independently and ignores an older range response', async () => {
    const initial = Promise.withResolvers<Response>()
    const staleDaily = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockReturnValueOnce(initial.promise)
      .mockReturnValueOnce(staleDaily.promise)
      .mockResolvedValueOnce(adminHistoryResponse('Past5Years', [{ periodStart: '2025-01-01', count: 7 }]))
      .mockResolvedValueOnce(adminHistoryResponse('Last30Days', [{ periodStart: '2026-01-30', count: 1 }]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const chart = await screen.findByRole('region', { name: 'Project Creation History' })
    const history = within(chart)
    const registration = within(screen.getByRole('region', { name: 'User Registration History' }))
    const select = history.getByRole('combobox', { name: 'Date range' })
    expect(select).toHaveValue('CurrentYear')
    expect(history.getByRole('status', { name: 'Loading current year project creation history' })).toBeInTheDocument()
    const projectHistoryIndicator = history.getByRole('status', { name: 'Loading current year project creation history' })
    expect(history.getByRole('heading', { name: 'Project Creation History' }).parentElement).toContainElement(projectHistoryIndicator)
    expect(projectHistoryIndicator).toBeVisible()
    expect(chart.querySelector('.admin-history-caption .loading-indicator')).not.toBeInTheDocument()
    expect(chart.querySelector('.admin-history-skeleton')).toBeInTheDocument()
    const registrationCaption = await registration.findByText('Showing Current Year (UTC)')

    await act(() => initial.resolve(adminProjectHistoryResponse()))
    const dataButton = history.getByRole('button', { name: 'View Data' })
    const drawer = openChartDataDrawer(chart, dataButton)
    const table = within(drawer).getByRole('table', { name: 'Current Year projects created (UTC)' })
    const month = new Intl.DateTimeFormat(undefined, { month: 'long', year: 'numeric', timeZone: 'UTC' })
    const january = month.format(new Date('2026-01-01T00:00:00Z'))
    const february = month.format(new Date('2026-02-01T00:00:00Z'))
    expect(within(table).getByRole('row', { name: `${january} 3` })).toBeInTheDocument()
    expect(within(table).getByRole('row', { name: `${february} 0` })).toBeInTheDocument()
    expect(chart.querySelector('svg polyline')).toBeInTheDocument()
    expect(Array.from(chart.querySelectorAll('svg rect title'), tooltip => tooltip.textContent)).toEqual([
      `${january} · 3 projects created`,
      `${february} · 0 projects created`,
    ])
    expect(chart.querySelectorAll('svg circle')[1]).toHaveAttribute('cy', chart.querySelector('svg line')!.getAttribute('y1'))

    expectDrawerReturnAction(drawer, 'Close chart data')
    const close = within(drawer).getByRole('button', { name: 'Close chart data' })
    fireEvent.click(close)
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()

    select.focus()
    fireEvent.change(select, { target: { value: 'Last30Days' } })
    expect(select).toHaveFocus()
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(7))
    expect(history.getByText('Showing Current Year (UTC)')).toBeInTheDocument()
    fireEvent.click(dataButton)
    expect(within(drawer).getByRole('table', { name: 'Current Year projects created (UTC)' })).toBe(table)
    fireEvent.click(close)

    fireEvent.change(select, { target: { value: 'Past5Years' } })
    const year = new Intl.DateTimeFormat(undefined, { year: 'numeric', timeZone: 'UTC' })
      .format(new Date('2025-01-01T00:00:00Z'))
    fireEvent.click(dataButton)
    expect(await within(drawer).findByRole('row', { name: `${year} 7` })).toBeInTheDocument()
    expect(chart.querySelector('svg rect title')).toHaveTextContent(`${year} · 7 projects created`)
    await act(() => staleDaily.resolve(adminHistoryResponse('Last30Days', [{ periodStart: '2026-01-30', count: 99 }])))
    expect(within(drawer).getByRole('table', { name: 'Past 5 Years projects created (UTC)' })).toBe(table)
    expect(within(drawer).queryByText('99')).not.toBeInTheDocument()

    fireEvent.click(close)
    fireEvent.change(select, { target: { value: 'Last30Days' } })
    const day = new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })
      .format(new Date('2026-01-30T00:00:00Z'))
    fireEvent.click(dataButton)
    expect(await within(drawer).findByRole('row', { name: `${day} 1` })).toBeInTheDocument()
    expect(chart.querySelector('svg rect title')).toHaveTextContent(`${day} · 1 project created`)
    expect(registration.getByRole('combobox', { name: 'Date range' })).toHaveValue('CurrentYear')
    expect(registration.getByText('Showing Current Year (UTC)')).toBe(registrationCaption)
    expect(fetcher.mock.calls.slice(5).map(([url]) => String(url))).toEqual(
      ['CurrentYear', 'Last30Days', 'Past5Years', 'Last30Days']
        .map(range => `https://localhost:7195/api/admin/projects/creation-history?range=${range}`),
    )
  })

  it('keeps project history visible through a failed range change and retries only that range', async () => {
    const retry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockResolvedValueOnce(jsonResponse({ message: 'Internal error' }, { status: 500 }))
      .mockReturnValueOnce(retry.promise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const chart = await screen.findByRole('region', { name: 'Project Creation History' })
    const history = within(chart)
    const select = history.getByRole('combobox', { name: 'Date range' })
    await history.findByRole('button', { name: 'View Data' })
    const caption = history.getByText('Showing Current Year (UTC)')
    const plot = chart.querySelector('svg')
    fireEvent.change(select, { target: { value: 'Past5Years' } })
    const retryButton = await history.findByRole('button', { name: 'Try again' })
    expect(history.getByRole('alert')).toHaveTextContent('Unable to load project creation history for Past 5 Years')
    retryButton.focus()
    fireEvent.click(retryButton)
    fireEvent.click(retryButton)
    expect(history.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
    expect(history.getByRole('heading', { name: 'Project Creation History' })).toHaveFocus()
    expect(history.getByRole('status')).toHaveTextContent('Retrying')
    expect(history.getByText('Showing Current Year (UTC)')).toBe(caption)
    expect(chart.querySelector('svg')).toBe(plot)

    await act(() => retry.resolve(adminHistoryResponse('Past5Years', [])))
    expect(history.getByText('No project creation history is available for this range.')).toBeInTheDocument()
    expect(history.queryByRole('alert')).not.toBeInTheDocument()
    expect(select).toHaveFocus()
    expect(fetcher.mock.calls.slice(6).map(([url]) => String(url))).toEqual(
      Array(2).fill('https://localhost:7195/api/admin/projects/creation-history?range=Past5Years'),
    )
  })

  it('keeps the chart and retry control stable through a failed range change and a delayed retry', async () => {
    const retry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockResolvedValueOnce(jsonResponse({ message: 'Internal error' }, { status: 500 }))
      .mockReturnValueOnce(retry.promise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const history = await screen.findByRole('region', { name: 'User Registration History' })
    const select = within(history).getByRole('combobox', { name: 'Date range' })
    await within(history).findByRole('button', { name: 'View Data' })
    const plot = history.querySelector('svg')
    fireEvent.change(select, { target: { value: 'Past5Years' } })
    const retryButton = await within(history).findByRole('button', { name: 'Try again' })
    expect(within(history).getByRole('alert')).toHaveTextContent('Unable to load registration history for Past 5 Years')
    retryButton.focus()
    fireEvent.click(retryButton)
    fireEvent.click(retryButton)

    expect(within(history).queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
    expect(within(history).getByRole('status')).toHaveTextContent('Retrying')
    expect(history.querySelector('.admin-history-skeleton-refresh')).toBeVisible()
    expect(history.querySelector('svg')).toBe(plot)
    expect(screen.getByRole('link', { name: 'Total Projects 8' })).toBeInTheDocument()

    await act(() => retry.resolve(adminHistoryResponse('Past5Years', [])))
    expect(within(history).getByText('No registration history is available for this range.')).toBeInTheDocument()
    expect(within(history).queryByRole('alert')).not.toBeInTheDocument()
    expect(select).toHaveFocus()
    expect(fetcher).toHaveBeenCalledTimes(8)
    expect(fetcher.mock.calls[7]?.[0]).toBe(fetcher.mock.calls[6]?.[0])
  })

  it('reuses a pending range request and ignores a failure from a superseded range', async () => {
    const initial = Promise.withResolvers<Response>()
    const daily = Promise.withResolvers<Response>()
    const retry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockReturnValueOnce(initial.promise)
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockReturnValueOnce(daily.promise)
      .mockReturnValueOnce(retry.promise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const chart = await screen.findByRole('region', { name: 'User Registration History' })
    const history = within(chart)
    const select = history.getByRole('combobox', { name: 'Date range' })
    const projectChart = within(screen.getByRole('region', { name: 'Project Creation History' }))
    const projectViewData = await projectChart.findByRole('button', { name: 'View Data' })

    fireEvent.change(select, { target: { value: 'Last30Days' } })
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(7))
    fireEvent.change(select, { target: { value: 'CurrentYear' } })
    await act(() => daily.resolve(jsonResponse({ message: 'Superseded failure' }, { status: 500 })))
    expect(history.queryByRole('alert')).not.toBeInTheDocument()
    expect(history.getByRole('status', { name: 'Loading current year registration history' })).toBeInTheDocument()
    expect(chart.querySelector('.admin-history-skeleton')).toBeVisible()
    expect(fetcher).toHaveBeenCalledTimes(7)

    await act(() => initial.resolve(jsonResponse({ message: 'Internal error' }, { status: 500 })))
    expect(history.getByRole('alert')).toHaveTextContent('Unable to load registration history for Current Year')
    const retryButton = history.getByRole('button', { name: 'Try again' })
    retryButton.focus()
    fireEvent.click(retryButton)
    fireEvent.click(retryButton)
    expect(history.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
    expect(chart.querySelector('.admin-history-skeleton:not(.admin-history-skeleton-refresh)')).toBeVisible()
    expect(history.getByRole('status')).toHaveTextContent('Retrying')

    await act(() => retry.resolve(adminHistoryResponse('CurrentYear', [{ periodStart: '2026-01-01', count: 0 }])))
    expect(history.getByText('Showing Current Year (UTC)')).toBeVisible()
    expect(chart.querySelector('svg rect title')).toHaveTextContent('0 registrations')
    expect(chart.querySelector('.admin-history-skeleton')).not.toBeInTheDocument()
    expect(history.queryByRole('alert')).not.toBeInTheDocument()
    expect(select).toHaveFocus()
    expect(projectChart.getByRole('button', { name: 'View Data' })).toBe(projectViewData)
    expect(fetcher.mock.calls.slice(6).map(([url]) => String(url))).toEqual(
      ['Last30Days', 'CurrentYear'].map(range => `https://localhost:7195/api/admin/users/registration-history?range=${range}`),
    )
  })

  it.each([401, 403])('applies the existing authorization behavior when registration history returns %s', async status => {
    const rangeResponse = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockReturnValueOnce(rangeResponse.promise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const history = await screen.findByRole('region', { name: 'User Registration History' })
    const viewDataButton = await within(history).findByRole('button', { name: 'View Data' })
    const rangeSelect = within(history).getByRole('combobox', { name: 'Date range' })
    fireEvent.change(rangeSelect, { target: { value: 'Past5Years' } })

    if (status === 403) {
      const drawer = openChartDataDrawer(history, viewDataButton)
      fireEvent.click(within(drawer).getByRole('button', { name: 'Close chart data' }))
      // Closing a native dialog returns focus to its trigger.
      viewDataButton.focus()
    }

    await act(() => rangeResponse.resolve(jsonResponse({ message: 'Restricted history' }, { status })))

    if (status === 401) {
      expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
    } else {
      expect(await within(history).findByRole('alert')).toHaveTextContent('You do not have permission to view user registration history.')
      expect(within(history).queryByRole('button', { name: 'View Data' })).not.toBeInTheDocument()
      expect(rangeSelect).toHaveFocus()
      expect(screen.getByRole('link', { name: 'Total Users 12' })).toBeInTheDocument()
    }
  })

  it.each([
    ['Total Users 12', '/administration/users', 'all', 'users'],
    ['Active Users 9', '/administration/users?status=active', 'active', 'users'],
    ['Deactivated Users 3', '/administration/users?status=inactive', 'inactive', 'users'],
    ['Total Projects 8', '/administration/projects', 'all', 'projects'],
    ['Active Projects 6', '/administration/projects?status=active', 'active', 'projects'],
    ['Inactive Projects 2', '/administration/projects?status=inactive', 'inactive', 'projects'],
  ])('opens the management view from the %s card', async (name, path, status, resource) => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockResolvedValueOnce(resource === 'users' ? adminUsersResponse() : adminProjectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/administration/dashboard')

    const card = await screen.findByRole('link', { name })
    expect(card).toHaveAttribute('href', path)
    expect(card.tabIndex).toBe(0)
    card.focus()
    expect(card).toHaveFocus()
    fireEvent.click(card)

    expect(await screen.findByRole('combobox', { name: 'Status' }, { timeout: 3000 })).toHaveValue(status)
    expect(screen.getByLabelText('Current path').textContent).toBe(path)
    await waitFor(() => expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/admin/${resource}?page=1&pageSize=20&status=${status}`,
      expect.objectContaining({ method: 'GET' }),
    ))
  })

  it.each([
    { moveFocus: false, expectedFocus: 'Total Users' },
    { moveFocus: true, expectedFocus: 'Projects' },
  ])('keeps dashboard sections stable and leaves focus on $expectedFocus after retry', async ({ moveFocus }) => {
    const initial = Promise.withResolvers<Response>()
    const retry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockReturnValueOnce(initial.promise)
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockReturnValueOnce(retry.promise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const statistics = await screen.findByRole('region', { name: 'User Statistics' })
    const projectStatistics = screen.getByRole('heading', { name: 'Project Statistics' })
    expect(within(statistics).getByRole('status')).toHaveTextContent('Loading user statistics')
    const indicator = within(statistics).getByRole('heading', { name: 'User Statistics' }).parentElement!.querySelector('.loading-indicator')!
    expect(indicator).toBeVisible()
    expect(statistics.querySelectorAll('.admin-statistics-placeholder')).toHaveLength(3)
    expect(within(statistics).queryByRole('link')).not.toBeInTheDocument()

    initial.resolve(jsonResponse({ message: 'Internal error' }, { status: 500 }))
    const retryButton = await within(statistics).findByRole('button', { name: 'Try again' })
    retryButton.focus()
    fireEvent.click(retryButton)

    expect(within(statistics).getByRole('status')).toHaveTextContent('Retrying')
    expect(indicator).toBeVisible()
    expect(within(statistics).getByRole('heading', { name: 'User Statistics' })).toHaveFocus()
    expect(statistics.querySelectorAll('.admin-statistics-placeholder')).toHaveLength(3)
    expect(within(statistics).queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
    fireEvent.click(retryButton)

    const projectsLink = within(screen.getByRole('navigation', { name: 'Admin navigation' }))
      .getByRole('link', { name: 'Projects' })
    if (moveFocus) {
      projectsLink.focus()
    }

    retry.resolve(jsonResponse({ totalUsers: 0, activeUsers: 0, deactivatedUsers: 0 }))
    const totalUsersLink = await within(statistics).findByRole('link', { name: 'Total Users 0' })
    expect(indicator).not.toBeVisible()
    expect(moveFocus ? projectsLink : totalUsersLink).toHaveFocus()
    expect(within(statistics).getByRole('link', { name: 'Active Users 0' })).toBeInTheDocument()
    expect(within(statistics).getByRole('link', { name: 'Deactivated Users 0' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Project Statistics' })).toBe(projectStatistics)
    expect(fetcher.mock.calls.map(([url]) => new URL(String(url)).pathname))
      .toEqual([
        '/api/auth/refresh', '/api/me', '/api/admin/users/statistics',
        '/api/admin/projects/statistics', '/api/admin/users/registration-history', '/api/admin/projects/creation-history', '/api/admin/users/statistics',
      ])
  })

  it('keeps the project retry control focused through a delayed failure and shows zero counts after recovery', async () => {
    const initial = Promise.withResolvers<Response>()
    const failedRetry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockReturnValueOnce(initial.promise)
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
      .mockReturnValueOnce(failedRetry.promise)
      .mockResolvedValueOnce(jsonResponse({ totalProjects: 0, activeProjects: 0, inactiveProjects: 0 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    const statistics = await screen.findByRole('region', { name: 'Project Statistics' })
    const userCard = await screen.findByRole('link', { name: 'Total Users 12' })
    expect(within(statistics).getByRole('status')).toHaveTextContent('Loading project statistics')
    const indicator = within(statistics).getByRole('heading', { name: 'Project Statistics' }).parentElement!.querySelector('.loading-indicator')!
    expect(indicator).toBeVisible()
    expect(statistics.querySelectorAll('.admin-statistics-placeholder')).toHaveLength(3)
    expect(within(statistics).queryByRole('link')).not.toBeInTheDocument()

    initial.resolve(jsonResponse({ message: 'Internal error' }, { status: 500 }))
    const retryButton = await within(statistics).findByRole('button', { name: 'Try again' })
    const retryStatus = within(statistics).getByRole('status')
    const errorMessage = within(statistics).getByText(/unable to load project statistics/i)
    expect(retryStatus).toBeEmptyDOMElement()
    retryButton.focus()
    fireEvent.click(retryButton)
    expect(errorMessage).toHaveAttribute('aria-hidden', 'true')
    expect(within(statistics).getByRole('status')).toBe(retryStatus)
    expect(retryStatus).toHaveTextContent('Retrying')
    expect(indicator).toBeVisible()
    expect(statistics.querySelectorAll('.admin-statistics-placeholder')).toHaveLength(3)
    expect(within(statistics).queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()

    failedRetry.resolve(jsonResponse({ message: 'Internal error' }, { status: 500 }))
    expect(await within(statistics).findByRole('button', { name: 'Try again' })).toBe(retryButton)
    expect(statistics.querySelector('.admin-statistics-placeholder')).not.toBeInTheDocument()
    expect(retryButton).toHaveFocus()
    expect(within(statistics).getByRole('status')).toBe(retryStatus)
    expect(retryStatus).toBeEmptyDOMElement()
    expect(errorMessage).toHaveAttribute('aria-hidden', 'false')
    expect(indicator).not.toBeVisible()
    fireEvent.click(retryButton)

    expect(await within(statistics).findByRole('link', { name: 'Total Projects 0' })).toHaveFocus()
    expect(within(statistics).getByRole('link', { name: 'Active Projects 0' })).toBeInTheDocument()
    expect(within(statistics).getByRole('link', { name: 'Inactive Projects 0' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Total Users 12' })).toBe(userCard)
  })

  it.each([
    { status: 401, resource: 'users', section: 'User Statistics', label: 'user statistics' },
    { status: 403, resource: 'users', section: 'User Statistics', label: 'user statistics' },
    { status: 401, resource: 'projects', section: 'Project Statistics', label: 'project statistics' },
    { status: 403, resource: 'projects', section: 'Project Statistics', label: 'project statistics' },
  ])('hides $label when the API returns $status', async ({ status, resource, section, label }) => {
    const deniedResponse = jsonResponse({
      message: 'Restricted statistics: 42',
      totalUsers: 42,
      totalProjects: 42,
    }, { status })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: jwtWithClaims({ role: 'Admin' }),
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(resource === 'users'
        ? deniedResponse
        : jsonResponse({ totalUsers: 12, activeUsers: 9, deactivatedUsers: 3 }))
      .mockResolvedValueOnce(resource === 'projects' ? deniedResponse : adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/dashboard')

    if (status === 401) {
      expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
    } else {
      const statistics = await screen.findByRole('region', { name: section })
      expect(await within(statistics).findByRole('alert')).toHaveTextContent(`You do not have permission to view ${label}.`)
      expect(within(statistics).queryByRole('link')).not.toBeInTheDocument()
    }
    expect(screen.queryByText(/restricted statistics|42/)).not.toBeInTheDocument()
  })

  it('redirects the admin root to Dashboard', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ totalUsers: 3, activeUsers: 2, deactivatedUsers: 1 }))
      .mockResolvedValueOnce(adminProjectStatisticsResponse())
      .mockResolvedValueOnce(adminHistoryResponse())
      .mockResolvedValueOnce(adminProjectHistoryResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/administration')

    expect(await screen.findByRole('heading', { name: 'Dashboard', level: 1 }))
      .toBeInTheDocument()
    expect(screen.getByLabelText(/current path/i))
      .toHaveTextContent('/administration/dashboard')
  })

  it('/administration/users lists, searches, and filters users', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(adminUsersResponse({
        items: [
          {
            userId: 'alan-user',
            email: 'alan@example.com',
            userName: 'alan',
            displayName: 'Alan Turing',
            createdAt: '2026-01-02T00:00:00Z',
            updatedAt: '2026-05-02T00:00:00Z',
            deactivatedAt: '2026-05-02T00:00:00Z',
            isActive: false,
            ownedProjectCount: 1,
            activeOwnedProjectCount: 0,
            inactiveOwnedProjectCount: 1,
            activeMembershipCount: 0,
            inactiveMembershipCount: 2,
            deactivatedProjectsCount: 2,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(adminUsersResponse({
        items: [],
        totalCount: 0,
        totalPages: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    expect(screen.getByText(/alan turing/i)).toBeInTheDocument()
    expect(screen.getByText(/owned 3 projects/i)).toBeInTheDocument()
    expect(screen.getByText(/active 4 memberships/i)).toBeInTheDocument()
    expect(screen.getAllByText(/^active$/i).length).toBeGreaterThan(0)
    expect(screen.getAllByText(/^inactive$/i).length).toBeGreaterThan(0)

    fireEvent.change(screen.getByRole('searchbox', { name: /search users/i }), {
      target: { value: 'alan' },
    })

    expect(await screen.findByText(/alan turing/i)).toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/users?page=1&pageSize=20&status=all&search=alan',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.change(screen.getByLabelText(/^status$/i), {
      target: { value: 'inactive' },
    })

    expect(await screen.findByText(/no users found/i)).toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/users?page=1&pageSize=20&status=inactive&search=alan',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/administration/users requires confirmation and refreshes after status changes', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(adminUsersResponse({
        items: [
          {
            userId: 'ada-user',
            email: 'ada@example.com',
            userName: 'ada',
            displayName: 'Ada Lovelace',
            createdAt: '2026-01-01T00:00:00Z',
            updatedAt: '2026-05-01T00:00:00Z',
            deactivatedAt: '2026-05-01T00:00:00Z',
            isActive: false,
            ownedProjectCount: 3,
            activeOwnedProjectCount: 2,
            inactiveOwnedProjectCount: 1,
            activeMembershipCount: 4,
            inactiveMembershipCount: 1,
            deactivatedProjectsCount: 2,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /deactivate ada lovelace/i }))

    const dialog = screen.getByRole('alertdialog', { name: /deactivate user/i })
    expect(within(dialog).getByText(/lose access until reactivated/i)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /^deactivate$/i }))

    const notification = await screen.findByText(/user deactivated/i)
    const usersListAfterAction = await screen.findByRole('list', { name: /^users$/i })
    expect(notification).toHaveClass('table-notification')
    expect(notification).toHaveClass('member-action-status')
    await waitFor(() => {
      expect(notification).toHaveClass('is-visible')
    })
    expect(
      notification.compareDocumentPosition(usersListAfterAction) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy()
    expect(await screen.findByRole('button', { name: /reactivate ada lovelace/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users/ada-user',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/administration/users lists owned active projects when deactivation is blocked', async () => {
    const blockedProjectNames = [
      'Enterprise Launch Roadmap With A Very Long Name That Needs To Wrap Across Narrow Dialogs',
      'Customer Success Migration',
    ]
    const blockedProjectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        error: `Cannot deactivate user because they own active projects. Transfer ownership first for:\n${blockedProjectNames.join('\n')}`,
      }, { status: 409 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /deactivate ada lovelace/i }))
    fireEvent.click(within(screen.getByRole('alertdialog', { name: /deactivate user/i })).getByRole('button', { name: /^deactivate$/i }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveClass('admin-user-deactivation-conflict')
    expect(alert).toHaveTextContent(/cannot deactivate user because they own active projects/i)
    const affectedProjectsList = within(alert).getByRole('list', { name: /affected active projects/i })
    expect(affectedProjectsList).toBeInTheDocument()
    expect(affectedProjectsList).toHaveClass('admin-user-deactivation-conflict-list')
    expect(within(alert).getAllByRole('listitem')).toHaveLength(blockedProjectNames.length)
    blockedProjectNames.forEach(projectName => {
      expect(within(alert).getByText(projectName)).toBeInTheDocument()
    })
    expect(alert).not.toHaveTextContent(blockedProjectId)
  })

  it('/administration/users preserves commas in a single owned active project name', async () => {
    const blockedProjectName = 'Sales, Marketing'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        error: `Cannot deactivate user because they own active projects. Transfer ownership first for:\n${blockedProjectName}`,
      }, { status: 409 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /deactivate ada lovelace/i }))
    fireEvent.click(within(screen.getByRole('alertdialog', { name: /deactivate user/i })).getByRole('button', { name: /^deactivate$/i }))

    const alert = await screen.findByRole('alert')
    const affectedProjects = within(alert).getAllByRole('listitem')
    expect(affectedProjects).toHaveLength(1)
    expect(affectedProjects[0]).toHaveTextContent(blockedProjectName)
  })

  it('/administration/users does not show deactivate actions for the current admin', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin', sub: 'ada-user' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        userId: 'ada-user',
        email: 'ada@example.com',
        userName: 'ada',
        displayName: 'Ada Lovelace',
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-05-01T00:00:00Z',
        deactivatedAt: null,
        isActive: true,
        ownedProjectCount: 3,
        activeOwnedProjectCount: 2,
        inactiveOwnedProjectCount: 1,
        activeMembershipCount: 4,
        inactiveMembershipCount: 1,
        deactivatedProjectsCount: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /deactivate ada lovelace/i }))
      .not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /reactivate alan turing/i }))
      .toBeInTheDocument()

    const usersList = screen.getByRole('list', { name: /^users$/i })
    fireEvent.click(within(usersList).getAllByRole('button', { name: /ada lovelace/i })[0])

    const drawer = await screen.findByRole('dialog', { name: /ada lovelace/i })
    expect(within(drawer).queryByRole('button', { name: /deactivate user/i }))
      .not.toBeInTheDocument()
  })

  it.each([
    { resource: 'users', response: adminUsersResponse },
    { resource: 'projects', response: adminProjectsResponse },
  ])('/administration/$resource restores the list loading state during retry', async ({ resource, response }) => {
    const retry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: jwtWithClaims({ role: 'Admin' }), expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ message: 'Temporary list failure' }, { status: 503 }))
      .mockReturnValueOnce(retry.promise)
      .mockResolvedValueOnce(response())
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/administration/${resource}`)

    const retryButton = await screen.findByRole('button', { name: 'Try again' }, { timeout: 3000 })
    const heading = screen.getByRole('heading', { name: new RegExp(`^${resource}$`, 'i'), level: 1 })
    retryButton.focus()
    fireEvent.click(retryButton)
    expect(heading).toHaveFocus()
    expect(screen.getByRole('heading', { name: `Loading ${resource}` })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()

    await act(() => retry.resolve(jsonResponse({ message: 'List retry failed' }, { status: 503 })))
    const restoredRetry = screen.getByRole('button', { name: 'Try again' })
    expect(restoredRetry).toHaveFocus()
    fireEvent.click(restoredRetry)
    expect(await screen.findByRole('list', { name: new RegExp(`^${resource}$`, 'i') })).toBeInTheDocument()
    expect(heading).toHaveFocus()
    expect(fetcher.mock.calls[3]?.[0]).toBe(fetcher.mock.calls[2]?.[0])
  })

  it.each([false, true])('/administration/users keeps drawer content stable through a delayed detail request (retry: %s)', async failFirst => {
    const user = (await adminUsersResponse().json()).items[1]
    let resolveDetails!: (value: Response) => void
    const details = new Promise<Response>(resolve => { resolveDetails = resolve })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: jwtWithClaims({ role: 'Admin' }), expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockReturnValueOnce(details)
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/administration/users')
    const list = await screen.findByRole('list', { name: /^users$/i }, { timeout: 3000 })
    fireEvent.click(within(list).getAllByRole('button', { name: /alan turing/i })[0])
    const drawer = await screen.findByRole('dialog', { name: /alan turing/i })
    const facts = drawer.querySelector('dl[aria-label="User facts"]')!
    const feedback = drawer.querySelector('.admin-user-drawer-feedback')!
    const returnAction = within(drawer).getByRole('button', { name: 'Close user details' })
    const reactivateAction = within(drawer).getByRole('button', { name: 'Reactivate user' })
    returnAction.focus()
    await waitFor(() => expect(within(drawer).getByRole('status')).toHaveTextContent('Loading user details'))
    expect(within(drawer).queryByRole('heading', { name: 'Loading user' })).not.toBeInTheDocument()
    expect(within(drawer).getByText('alan@example.com')).toBeInTheDocument()
    expect(feedback.nextElementSibling).toBe(facts)
    await act(async () => resolveDetails(failFirst
      ? jsonResponse({ error: 'Temporary user lookup failure.' }, { status: 503 })
      : jsonResponse(user)))
    if (failFirst) {
      expect(await within(drawer).findByRole('alert')).toHaveTextContent('Temporary user lookup failure.')
      let resolveRetry!: (value: Response) => void
      const retryDetails = new Promise<Response>(resolve => { resolveRetry = resolve })
      fetcher.mockReturnValueOnce(retryDetails)
      const retry = within(drawer).getByRole('button', { name: 'Retry' })
      retry.focus()
      fireEvent.click(retry)
      expect(within(drawer).queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument()
      expect(feedback).toHaveFocus()
      expect(within(drawer).queryByRole('alert')).not.toBeInTheDocument()
      const loadingStatus = within(drawer).getByRole('status')
      expect(loadingStatus).toHaveTextContent('Loading user details')
      expect(loadingStatus.closest('[aria-busy="true"]')).toBeNull()
      expect(facts).toHaveAttribute('aria-busy', 'true')
      expect(feedback.nextElementSibling).toBe(facts)
      expect(within(drawer).getByText('alan@example.com')).toBeInTheDocument()
      await act(async () => resolveRetry(jsonResponse({ error: 'User lookup failed again.' }, { status: 503 })))
      expect(within(drawer).getByRole('alert')).toHaveTextContent('User lookup failed again.')
      const restoredRetry = within(drawer).getByRole('button', { name: 'Retry' })
      expect(restoredRetry).toHaveFocus()

      fetcher.mockResolvedValueOnce(jsonResponse(user))
      fireEvent.click(restoredRetry)
      await waitFor(() => expect(returnAction).toHaveFocus())
      expect(within(drawer).queryByRole('alert')).not.toBeInTheDocument()
    } else {
      expect(returnAction).toHaveFocus()
    }
    expect(screen.getByRole('dialog', { name: /alan turing/i })).toBe(drawer)
    expect(drawer.querySelector('.admin-user-drawer-feedback')).toBe(feedback)
    expect(feedback.nextElementSibling).toBe(facts)
    expect(within(drawer).getByRole('button', { name: 'Close user details' })).toBe(returnAction)
    expect(within(drawer).getByRole('button', { name: 'Reactivate user' })).toBe(reactivateAction)
    expect(within(drawer).queryByRole('status')).not.toBeInTheDocument()
    expect(drawer.querySelector('.loading-indicator')).toHaveAttribute('aria-hidden', 'true')
    expect(facts).toHaveAttribute('aria-busy', 'false')
  })

  it('/administration/users opens inactive account history and reactivates after confirmation', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        userId: 'alan-user',
        email: 'alan@example.com',
        userName: 'alan',
        displayName: 'Alan Turing',
        createdAt: '2026-01-02T00:00:00Z',
        updatedAt: '2026-05-02T00:00:00Z',
        deactivatedAt: '2026-05-02T00:00:00Z',
        isActive: false,
        ownedProjectCount: 1,
        activeOwnedProjectCount: 0,
        inactiveOwnedProjectCount: 1,
        activeMembershipCount: 0,
        inactiveMembershipCount: 2,
        deactivatedProjectsCount: 2,
      }))
      .mockResolvedValueOnce(jsonResponse({
        items: [{
          id: 'deactivation',
          userId: 'alan-user',
          eventType: 'UserAccountDeactivated',
          action: 'Deactivated',
          occurredAt: '2026-05-02T00:00:00Z',
          actor: { userId: 'admin-id', displayName: 'Current Admin Name', email: null },
          fieldChanges: [{ fieldName: 'IsActive', oldValue: 'True', newValue: 'False', oldValueLabel: null, newValueLabel: null }],
        }],
        hasMore: false,
        nextCursor: null,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        userId: 'alan-user',
        email: 'alan@example.com',
        userName: 'alan',
        displayName: 'Alan Turing',
        createdAt: '2026-01-02T00:00:00Z',
        updatedAt: '2026-05-03T00:00:00Z',
        deactivatedAt: null,
        isActive: true,
        ownedProjectCount: 1,
        activeOwnedProjectCount: 1,
        inactiveOwnedProjectCount: 0,
        activeMembershipCount: 1,
        inactiveMembershipCount: 1,
        deactivatedProjectsCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/alan turing/i)).toBeInTheDocument()
    const usersList = screen.getByRole('list', { name: /^users$/i })
    fireEvent.click(within(usersList).getAllByRole('button', { name: /alan turing/i })[0])

    const drawer = await screen.findByRole('dialog', { name: /alan turing/i })
    expect(within(drawer).getByText(/alan@example.com/i)).toBeInTheDocument()
    expect(within(drawer).queryByText(/alan-user/i)).not.toBeInTheDocument()
    expect(within(drawer).getByRole('button', { name: /view owned projects/i }))
      .toBeInTheDocument()
    expect(within(drawer).getAllByText(/^inactive$/i).length).toBeGreaterThan(0)
    expect(within(drawer).getByText(/^active owned$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/^inactive owned$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/^active memberships$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/^inactive memberships$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/^deactivated projects history$/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users/alan-user',
      expect.objectContaining({ method: 'GET' }),
    )

    const actions = within(drawer).getByRole('navigation', { name: 'User actions' })
    const ownedProjects = within(actions).getByRole('button', { name: 'View owned projects' })
    expect(ownedProjects).toHaveClass('project-side-action')
    expect(ownedProjects.nextElementSibling).toHaveClass('project-side-action-separator')
    const reactivate = within(actions).getByRole('button', { name: 'Reactivate user' })
    const returnAction = within(actions).getByRole('button', { name: 'Close user details' })
    const historyAction = within(actions).getByRole('button', { name: 'View account activity history' })
    expect(reactivate).toHaveClass('project-side-action')
    expect(reactivate.nextElementSibling).toHaveClass('project-side-action-separator')
    expect(reactivate.nextElementSibling?.nextElementSibling).toBe(historyAction)
    expect(historyAction.nextElementSibling).toHaveClass('project-side-action-separator')
    expect(historyAction.nextElementSibling?.nextElementSibling).toBe(returnAction)

    historyAction.focus()
    fireEvent.click(historyAction)
    const history = screen.getByRole('dialog', { name: 'Activity History' })
    const deactivation = await within(history).findByRole('row', { name: /User Account Deactivated/ })
    expect(deactivation).toHaveTextContent('Current Admin Name')
    expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/admin/users/alan-user/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
    fireEvent.keyDown(within(history).getByRole('button', { name: 'Close activity history' }), { key: 'Escape' })
    expect(history).not.toBeInTheDocument()
    expect(drawer).toBeInTheDocument()
    expect(historyAction).toHaveFocus()

    fireEvent.click(within(drawer).getByRole('button', { name: /reactivate user/i }))
    const dialog = screen.getByRole('alertdialog', { name: /reactivate user/i })
    fireEvent.click(within(dialog).getByRole('button', { name: /^reactivate$/i }))

    expect(await screen.findByText(/user reactivated/i)).toBeInTheDocument()
    expect(within(drawer).getAllByText(/^active$/i).length).toBeGreaterThan(0)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users/alan-user/reactivate',
      expect.objectContaining({ method: 'PATCH' }),
    )
  })

  it('/administration/users closes the user drawer with Escape', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        userId: 'alan-user',
        email: 'alan@example.com',
        userName: 'alan',
        displayName: 'Alan Turing',
        createdAt: '2026-01-02T00:00:00Z',
        updatedAt: '2026-05-02T00:00:00Z',
        deactivatedAt: null,
        isActive: true,
        ownedProjectCount: 0,
        activeOwnedProjectCount: 0,
        inactiveOwnedProjectCount: 0,
        activeMembershipCount: 0,
        inactiveMembershipCount: 0,
        deactivatedProjectsCount: 0,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/users')

    expect(await screen.findByText(/alan turing/i)).toBeInTheDocument()
    const usersList = screen.getByRole('list', { name: /^users$/i })
    fireEvent.click(within(usersList).getAllByRole('button', { name: /alan turing/i })[0])

    expectDrawerReturnAction(await screen.findByRole('dialog', { name: /alan turing/i }), 'Close user details')
    fireEvent.keyDown(document, { key: 'Escape' })

    expect(screen.queryByRole('dialog', { name: /alan turing/i })).not.toBeInTheDocument()
  })

  it('/administration/users hides owned-project navigation when the selected user owns no projects', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminUsersResponse({
        items: [
          {
            userId: 'alan-user',
            email: 'alan@example.com',
            userName: 'alan',
            displayName: 'Alan Turing',
            createdAt: '2026-01-02T00:00:00Z',
            updatedAt: '2026-05-02T00:00:00Z',
            deactivatedAt: null,
            isActive: true,
            ownedProjectCount: 0,
            activeOwnedProjectCount: 0,
            inactiveOwnedProjectCount: 0,
            activeMembershipCount: 0,
            inactiveMembershipCount: 0,
            deactivatedProjectsCount: 0,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(jsonResponse({
        userId: 'alan-user',
        email: 'alan@example.com',
        userName: 'alan',
        displayName: 'Alan Turing',
        createdAt: '2026-01-02T00:00:00Z',
        updatedAt: '2026-05-02T00:00:00Z',
        deactivatedAt: null,
        isActive: true,
        ownedProjectCount: 0,
        activeOwnedProjectCount: 0,
        inactiveOwnedProjectCount: 0,
        activeMembershipCount: 0,
        inactiveMembershipCount: 0,
        deactivatedProjectsCount: 0,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithHistoryControls('/administration/users')

    expect(await screen.findByText(/alan turing/i)).toBeInTheDocument()
    const usersList = screen.getByRole('list', { name: /^users$/i })
    fireEvent.click(within(usersList).getAllByRole('button', { name: /alan turing/i })[0])

    const drawer = await screen.findByRole('dialog', { name: /alan turing/i })
    expect(within(drawer).queryByRole('button', { name: /view owned projects/i }))
      .not.toBeInTheDocument()

    expect(screen.getByLabelText(/current path/i)).toHaveTextContent(
      '/administration/users?userId=alan-user',
    )
    expect(fetcher).not.toHaveBeenCalledWith(
      expect.stringContaining('/admin/projects'),
      expect.anything(),
    )
  })

  it('/administration/users navigates to owned projects when the selected user owns projects', async () => {
    const adaDetails = {
      userId: 'ada-user',
      email: 'ada@example.com',
      userName: 'ada',
      displayName: 'Ada Lovelace',
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-05-01T00:00:00Z',
      deactivatedAt: null,
      isActive: true,
      ownedProjectCount: 3,
      activeOwnedProjectCount: 2,
      inactiveOwnedProjectCount: 1,
      activeMembershipCount: 4,
      inactiveMembershipCount: 1,
      deactivatedProjectsCount: 2,
    }
    const filteredUsersPage = adminUsersResponse({
      items: [adaDetails],
      page: 2,
      pageSize: 10,
      totalCount: 11,
      totalPages: 2,
    })
    const fetcher = vi.fn<typeof fetch>(async (input) => {
      const url = input.toString()

      if (url.endsWith('/auth/refresh')) {
        return jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }

      if (url.endsWith('/me')) {
        return profileResponse()
      }

      if (url.includes('/admin/users/ada-user')) {
        return jsonResponse(adaDetails)
      }

      if (url.includes('/admin/users?')) {
        return filteredUsersPage
      }

      if (url.includes('/admin/projects?')) {
        return adminProjectsResponse({
          items: [
            adminProjectsResponseProject({
              ownerId: 'ada-user',
              ownerDisplayName: 'Ada Lovelace',
            }),
          ],
          totalCount: 1,
        })
      }

      return jsonResponse({ error: 'Unexpected request.' }, { status: 500 })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithHistoryControls('/administration/users?page=2&pageSize=10&search=ada&status=active')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    const usersList = screen.getByRole('list', { name: /^users$/i })
    fireEvent.click(within(usersList).getAllByRole('button', { name: /ada lovelace/i })[0])

    const drawer = await screen.findByRole('dialog', { name: /ada lovelace/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /view owned projects/i }))

    expect(await screen.findByRole('heading', { name: /^projects$/i })).toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/projects?page=1&pageSize=20&status=all&ownerId=ada-user',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    const projectToolbar = screen.getByLabelText(/project search and filters/i)
    expect(within(projectToolbar).getByRole('button', {
      name: /clear owner filter/i,
    })).toBeInTheDocument()
    expect(screen.getByLabelText(/current path/i)).toHaveTextContent(
      '/administration/projects?ownerId=ada-user',
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users?page=2&pageSize=10&status=active&search=ada',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/administration/users clears URL-backed filters and drawer when navigating to the bare users route', async () => {
    const adaDetails = {
      userId: 'ada-user',
      email: 'ada@example.com',
      userName: 'ada',
      displayName: 'Ada Lovelace',
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-05-01T00:00:00Z',
      deactivatedAt: null,
      isActive: true,
      ownedProjectCount: 3,
      activeOwnedProjectCount: 2,
      inactiveOwnedProjectCount: 1,
      activeMembershipCount: 4,
      inactiveMembershipCount: 1,
      deactivatedProjectsCount: 2,
    }
    const fetcher = vi.fn<typeof fetch>(async (input) => {
      const url = input.toString()

      if (url.endsWith('/auth/refresh')) {
        return jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }

      if (url.endsWith('/me')) {
        return profileResponse()
      }

      if (url.includes('/admin/users/ada-user')) {
        return jsonResponse(adaDetails)
      }

      if (url.includes('/admin/users?') && url.includes('search=ada')) {
        return adminUsersResponse({
          items: [adaDetails],
          page: 2,
          pageSize: 10,
          totalCount: 11,
          totalPages: 2,
        })
      }

      if (url.includes('/admin/users?')) {
        return adminUsersResponse()
      }

      return jsonResponse({ error: 'Unexpected request.' }, { status: 500 })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/administration/users?page=2&pageSize=10&search=ada&status=active&userId=ada-user')

    expect(await screen.findByRole('dialog', { name: /ada lovelace/i })).toBeInTheDocument()
    expect(screen.getByRole('searchbox', { name: /search users/i })).toHaveValue('ada')
    expect(screen.getByLabelText(/^status$/i)).toHaveValue('active')

    const adminNavigation = screen.getByRole('navigation', { name: /admin navigation/i })
    fireEvent.click(within(adminNavigation).getByRole('link', { name: /^users$/i }))

    await waitFor(() => {
      expect(screen.getByLabelText(/current path/i)).toHaveTextContent('/administration/users')
    })
    expect(screen.getByRole('searchbox', { name: /search users/i })).toHaveValue('')
    expect(screen.getByLabelText(/^status$/i)).toHaveValue('all')
    expect(screen.queryByRole('dialog', { name: /ada lovelace/i })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/users?page=1&pageSize=20&status=all',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/administration/projects clears URL-backed owner filters when navigating to the bare projects route', async () => {
    const fetcher = vi.fn<typeof fetch>(async (input) => {
      const url = input.toString()

      if (url.endsWith('/auth/refresh')) {
        return jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }

      if (url.endsWith('/me')) {
        return profileResponse()
      }

      if (url.includes('/admin/projects?') && url.includes('ownerId=ada-user')) {
        return adminProjectsResponse({
          items: [
            adminProjectsResponseProject({
              ownerId: 'ada-user',
              ownerDisplayName: 'Ada Lovelace',
            }),
          ],
          totalCount: 1,
        })
      }

      if (url.includes('/admin/projects?')) {
        return adminProjectsResponse()
      }

      return jsonResponse({ error: 'Unexpected request.' }, { status: 500 })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/administration/projects?ownerId=ada-user')

    expect(await screen.findByText(/ada lovelace/i)).toBeInTheDocument()
    const projectToolbar = screen.getByLabelText(/project search and filters/i)
    expect(within(projectToolbar).getByRole('button', {
      name: /clear owner filter/i,
    })).toBeInTheDocument()

    const adminNavigation = screen.getByRole('navigation', { name: /admin navigation/i })
    fireEvent.click(within(adminNavigation).getByRole('link', { name: /^projects$/i }))

    await waitFor(() => {
      expect(screen.getByLabelText(/current path/i)).toHaveTextContent('/administration/projects')
    })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/projects?page=1&pageSize=20&status=all',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(within(projectToolbar).queryByRole('button', {
      name: /clear owner filter/i,
    })).not.toBeInTheDocument()
  })

  it('/administration/projects lists all projects with owner and lifecycle visibility', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(adminProjectsResponse())
      .mockResolvedValueOnce(adminProjectsResponse({
        items: [
          adminProjectsResponseProject({
            projectName: 'Archived Migration',
            description: 'Closed migration project.',
            isActive: false,
            ownerId: 'inactive-owner',
            ownerEmail: 'inactive@example.com',
            ownerUserName: 'inactive-owner',
            ownerDisplayName: 'Inactive Owner',
            ownerIsActive: false,
            startDate: null,
            endDate: '2026-04-20T00:00:00Z',
            updatedAt: '2026-04-20T00:00:00Z',
            deactivatedAt: '2026-04-21T00:00:00Z',
            boardCount: 1,
            memberCount: 1,
            activeMemberCount: 1,
          }),
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(adminProjectsResponse({
        items: [
          adminProjectsResponseProject({
            projectName: 'Archived Migration',
            description: 'Closed migration project.',
            isActive: false,
            ownerId: 'inactive-owner',
            ownerEmail: 'inactive@example.com',
            ownerUserName: 'inactive-owner',
            ownerDisplayName: 'Inactive Owner',
            ownerIsActive: false,
            startDate: null,
            endDate: '2026-04-20T00:00:00Z',
            updatedAt: '2026-04-20T00:00:00Z',
            deactivatedAt: '2026-04-21T00:00:00Z',
            boardCount: 1,
            memberCount: 1,
            activeMemberCount: 1,
          }),
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/projects')

    expect(await screen.findByText(/launch roadmap/i)).toBeInTheDocument()
    expect(screen.getByRole('searchbox', { name: /search projects/i })).toBeInTheDocument()
    expect(screen.getByLabelText(/^status$/i)).toHaveValue('all')
    expect(screen.getByText(/archived migration/i)).toBeInTheDocument()
    expect(screen.getByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getAllByText(/inactive owner/i).length).toBeGreaterThan(0)
    expect(screen.queryByRole('link', { name: /boards/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/projects?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )

    fireEvent.click(screen.getByRole('button', { name: /launch roadmap/i }))
    const drawer = screen.getByRole('dialog', { name: /launch roadmap/i })
    expectDrawerReturnAction(drawer, 'Close project overview')
    expect(within(drawer).getByText(/^owner$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/ada owner/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/^active members$/i)).toBeInTheDocument()
    expect(within(drawer).getByRole('link', { name: /view details/i })).toHaveAttribute(
      'href',
      '/administration/projects/11111111-1111-1111-1111-111111111111',
    )
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )

    fireEvent.keyDown(document, { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: /launch roadmap/i })).not.toBeInTheDocument()

    fireEvent.change(screen.getByRole('searchbox', { name: /search projects/i }), {
      target: { value: 'archive' },
    })
    fireEvent.change(screen.getByLabelText(/^status$/i), {
      target: { value: 'inactive' },
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/projects?page=1&pageSize=20&status=inactive&search=archive',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/administration/projects/:projectId shows project details, members, and transfers ownership', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse(adminProjectsResponseProject()))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        pageSize: 50,
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(adminUserLookupResponse({
        pageSize: 10,
        items: [
          {
            id: 'former-member',
            email: 'former@example.com',
            displayName: 'Former Member',
          },
        ],
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        pageSize: 10,
        items: [
          {
            userId: 'former-member',
            email: 'former@example.com',
            userName: 'former-member',
            displayName: 'Former Member',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(adminProjectsResponseProject({
        ownerId: 'former-member',
        ownerEmail: 'former@example.com',
        ownerUserName: 'former-member',
        ownerDisplayName: 'Former Member',
      })))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /launch roadmap/i })).toBeInTheDocument()
    expect(screen.getByText(/coordinate the launch milestones/i)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /back to projects/i })).toHaveAttribute(
      'href',
      '/administration/projects',
    )
    expect(screen.queryByText(/governance view for ownership/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/current and former project members/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: /^transfer ownership$/i })).not.toBeInTheDocument()
    expect(screen.getAllByText(/^owner$/i).length).toBeGreaterThan(0)
    expect(screen.getAllByText(/ada owner/i).length).toBeGreaterThan(0)
    expect(screen.getByText(/3 boards/i)).toBeInTheDocument()
    expect(screen.getAllByText(/2 members/i).length).toBeGreaterThan(0)
    const projectMembersList = screen.getByRole('list', { name: /project members/i })
    expect(within(projectMembersList).getByText(/former member/i)).toBeInTheDocument()
    expect(within(projectMembersList).getByRole('button', { name: /transfer ownership to former member/i }))
      .toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /boards/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/projects/11111111-1111-1111-1111-111111111111',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )

    fireEvent.change(screen.getByLabelText(/items per page/i), {
      target: { value: '50' },
    })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=50&status=all',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(screen.getByRole('button', { name: /^transfer ownership$/i }))
    const ownershipModal = await screen.findByRole('dialog', { name: /^transfer ownership$/i })
    expect(within(ownershipModal).getByLabelText(/find active users/i)).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users/lookup?page=1&pageSize=10',
      expect.objectContaining({ method: 'GET' }),
    )

    fireEvent.change(within(ownershipModal).getByLabelText(/find active users/i), {
      target: { value: 'former' },
    })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/users/lookup?page=1&pageSize=10&search=former',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(
      within(ownershipModal).getByRole('button', { name: /transfer ownership to former member/i }),
    )
    const dialog = screen.getByRole('alertdialog', { name: /transfer ownership/i })
    expect(ownershipModal).toBeInTheDocument()
    expect(dialog).toHaveTextContent(/ada owner will remain an active member unless this would exceed the active project limit/i)
    fireEvent.click(within(dialog).getByRole('button', { name: /^transfer$/i }))

    expect(await screen.findByText(/project owner updated/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/projects/11111111-1111-1111-1111-111111111111/former-member/ownership',
      expect.objectContaining({ method: 'PATCH' }),
    )
  })

  it('/administration/projects/:projectId hides owner candidate pagination when only the current owner matches', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse(adminProjectsResponseProject()))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(adminUserLookupResponse({
        pageSize: 10,
        items: [
          {
            id: 'owner-user',
            email: 'ada@example.com',
            displayName: 'Ada Owner',
          },
        ],
        totalCount: 1,
        totalPages: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /^transfer ownership$/i }))
    const ownershipModal = await screen.findByRole('dialog', { name: /^transfer ownership$/i })

    fireEvent.change(within(ownershipModal).getByLabelText(/find active users/i), {
      target: { value: 'admin' },
    })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    expect(await within(ownershipModal).findByText(/no eligible users found/i)).toBeInTheDocument()
    expect(within(ownershipModal).queryByRole('navigation', { name: /ownership candidate pagination/i }))
      .not.toBeInTheDocument()
  })

  it('/administration/projects/:projectId refreshes owner candidates when search is cleared', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse(adminProjectsResponseProject()))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(adminUserLookupResponse({
        page: 1,
        pageSize: 10,
        totalCount: 1,
        totalPages: 1,
        items: [
          {
            id: 'former-member',
            email: 'former@example.com',
            displayName: 'Former Member',
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /^transfer ownership$/i }))
    const ownershipModal = await screen.findByRole('dialog', { name: /^transfer ownership$/i })
    const searchInput = within(ownershipModal).getByLabelText(/find active users/i)

    fireEvent.change(searchInput, {
      target: { value: 'former' },
    })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    expect(await within(ownershipModal).findByText(/former member/i)).toBeInTheDocument()

    fireEvent.change(searchInput, {
      target: { value: '' },
    })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    await waitFor(() => {
      expect(within(ownershipModal).queryByText(/former member/i)).not.toBeInTheDocument()
    })
    expect(within(ownershipModal).queryByRole('button', { name: /transfer ownership to former member/i }))
      .not.toBeInTheDocument()
    expect(within(ownershipModal).queryByRole('navigation', { name: /ownership candidate pagination/i }))
      .not.toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/admin/users/lookup?page=1&pageSize=10',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/administration/projects/:projectId keeps owner candidates visible while paginating', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let resolveNextCandidates!: (response: Response) => void
    const nextCandidatesPromise = new Promise<Response>((resolve) => {
      resolveNextCandidates = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Admin' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse(adminProjectsResponseProject()))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(adminUserLookupResponse({
        page: 1,
        pageSize: 10,
        totalCount: 2,
        totalPages: 2,
        items: [
          {
            id: 'former-member',
            email: 'former@example.com',
            displayName: 'Former Member',
          },
        ],
      }))
      .mockReturnValueOnce(nextCandidatesPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/administration/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /^transfer ownership$/i }))
    const ownershipModal = await screen.findByRole('dialog', { name: /^transfer ownership$/i })

    fireEvent.change(within(ownershipModal).getByLabelText(/find active users/i), {
      target: { value: 'member' },
    })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    expect(await within(ownershipModal).findByText(/former member/i)).toBeInTheDocument()
    fireEvent.click(within(ownershipModal).getByRole('button', { name: /^next$/i }))

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/admin/users/lookup?page=2&pageSize=10&search=member',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(within(ownershipModal).getByText(/former member/i)).toBeInTheDocument()
    expect(within(ownershipModal).queryByText(/finding active users/i)).not.toBeInTheDocument()

    await act(async () => {
      resolveNextCandidates(adminUserLookupResponse({
        page: 2,
        pageSize: 10,
        totalCount: 2,
        totalPages: 2,
        items: [
          {
            id: 'alan-user',
            email: 'alan@example.com',
            displayName: 'Alan Turing',
          },
        ],
      }))
      await nextCandidatesPromise
    })

    expect(await within(ownershipModal).findByText(/alan turing/i)).toBeInTheDocument()
  })

  it.each(['/administration', '/administration/users', '/administration/projects', '/administration/dashboard'])('redirects non-admin users from %s to Projects', async path => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: jwtWithClaims({ role: 'Member' }),
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe(path)

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()
    expect(screen.getByLabelText(/current path/i)).toHaveTextContent('/projects')
    expect(screen.queryByRole('navigation', { name: /admin navigation/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /^admin$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Dashboard', level: 1 })).not.toBeInTheDocument()
    expect(fetcher.mock.calls.some(([input]) => new URL(String(input)).pathname.startsWith('/api/admin/'))).toBe(false)
  })

  it.each(['/dashboard', '/administration', '/administration/dashboard'])('redirects unauthenticated users from %s to login', async path => {
    renderRoute(path)

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
  })

  it('opens Dashboard from the primary Admin link on Projects', async () => {
    mockAdminDashboardNavigationRequests()

    renderRoute('/projects')

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()
    const adminLink = within(screen.getByRole('navigation', { name: 'Primary navigation' }))
      .getByRole('link', { name: 'Admin' })
    expect(adminLink).not.toHaveClass('active')
    expect(adminLink).not.toHaveAttribute('aria-current')
    fireEvent.click(adminLink)
    expect(await screen.findByRole('heading', { name: 'Dashboard', level: 1 })).toBeInTheDocument()
    expect(adminLink).toHaveClass('active')
    expect(adminLink).toHaveAttribute('aria-current', 'page')
  })

  it('/projects loads and displays authenticated project overviews', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()
    expect(screen.getByText(/coordinate the launch milestones/i)).toBeInTheDocument()
    expect(screen.getByText(/5 boards/i)).toBeInTheDocument()
    expect(screen.getByText(/12 members/i)).toBeInTheDocument()
    expect(within(screen.getByRole('button', { name: /launch roadmap/i })).getByText(/^active$/i)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /archived migration/i })).toBeInTheDocument()
    expect(screen.getByText(/no description provided/i)).toBeInTheDocument()
    expect(within(screen.getByRole('button', { name: /archived migration/i })).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /project pagination/i }))
      .toHaveTextContent(/page 1 of 1/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects?page=1&pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects validates required project fields in the create modal before submitting', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(screen.getByText(/project name is required/i)).toBeInTheDocument()
    expect(screen.getByText(/project description is required/i)).toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledTimes(3)
    })
  })

  it('/projects validates create-project date ranges before submitting', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(screen.getByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site.' },
    })
    fireEvent.change(screen.getByLabelText(/end date/i), {
      target: { value: '2026-05-10' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(screen.getByText(/start date is required/i)).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/start date/i), {
      target: { value: '2026-05-15' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(screen.getByText(/end date cannot be earlier/i)).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/projects',
      expect.objectContaining({ method: 'POST' }),
    )
  })

  it('/projects asks for confirmation when canceling a drafted project', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    fireEvent.change(screen.getByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.click(screen.getByRole('button', { name: /^cancel$/i }))

    expect(screen.getByRole('alertdialog', { name: /discard changes/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /create project/i }))
      .toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /keep editing/i }))

    expect(screen.queryByRole('alertdialog', { name: /discard changes/i }))
      .not.toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /create project/i }))
      .toBeInTheDocument()
  })

  it('/projects submits a project from the create modal and redirects to its details page', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: '33333333-3333-3333-3333-333333333333',
        name: 'Website Refresh',
        description: 'Replace the marketing site.',
      }))
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Website Refresh',
        description: 'Replace the marketing site.',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: '  Website Refresh  ' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: '  Replace the marketing site.  ' },
    })
    fireEvent.change(screen.getByLabelText(/start date/i), {
      target: { value: '2026-05-15' },
    })
    fireEvent.change(screen.getByLabelText(/end date/i), {
      target: { value: '2026-05-29' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(await screen.findByRole('heading', { name: /website refresh/i }))
      .toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects',
      expect.objectContaining({
        body: JSON.stringify({
          name: 'Website Refresh',
          description: 'Replace the marketing site.',
          startDate: new Date(Date.UTC(2026, 4, 15)).toISOString(),
          endDate: new Date(Date.UTC(2026, 4, 29)).toISOString(),
        }),
        method: 'POST',
      }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/33333333-3333-3333-3333-333333333333',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects prevents closing the create modal while submission is pending', async () => {
    let resolveCreate!: (response: Response) => void
    const createPromise = new Promise<Response>((resolve) => {
      resolveCreate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockReturnValueOnce(createPromise)
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Website Refresh',
        description: 'Replace the marketing site.',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(screen.getByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site.' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(screen.getByRole('button', { name: /^cancel$/i }))
      .toBeDisabled()

    fireEvent.click(screen.getByRole('button', { name: /^cancel$/i }))

    expect(screen.getByRole('dialog', { name: /create project/i }))
      .toBeInTheDocument()

    await act(async () => {
      resolveCreate(jsonResponse({
        id: '33333333-3333-3333-3333-333333333333',
        name: 'Website Refresh',
        description: 'Replace the marketing site.',
      }))
      await createPromise
    })

    expect(await screen.findByRole('heading', { name: /website refresh/i }))
      .toBeInTheDocument()
  })

  it('/projects displays duplicate-name conflicts returned by the API in the create modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project name already exists.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site.' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /project name already exists/i,
    )
  })

  it('/projects replaces create-project API errors on retry', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project name already exists.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project description is required.' },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site.' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /project name already exists/i,
    )

    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site with updated copy.' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(
        /project description is required/i,
      )
    })
    expect(screen.queryByText(/project name already exists/i)).not.toBeInTheDocument()
  })

  it('/projects displays readable API validation errors in the create modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project description is required.' },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    fireEvent.click(await screen.findByRole('button', { name: /^create project$/i }))
    const createDialog = screen.getByRole('dialog', { name: /create project/i })

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: 'Website Refresh' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: 'Replace the marketing site.' },
    })
    fireEvent.click(
      within(createDialog).getByRole('button', { name: /^create project$/i }),
    )

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /project description is required/i,
    )
  })

  it('/projects shows a loading state while projects are loading', async () => {
    let resolveProjects!: (response: Response) => void
    const projectsPromise = new Promise<Response>((resolve) => {
      resolveProjects = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockReturnValueOnce(projectsPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByText(/loading projects/i)).toBeInTheDocument()

    await act(async () => {
      resolveProjects(projectsResponse())
      await projectsPromise
    })

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()
  })

  it('/projects displays an empty state when the user has no projects', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        totalPages: 0,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByRole('heading', { name: /no projects yet/i }))
      .toBeInTheDocument()
    expect(screen.getByText(/projects you own or belong to will appear here/i))
      .toBeInTheDocument()
    expect(
      screen.queryByRole('navigation', { name: /project pagination/i }),
    ).not.toBeInTheDocument()
  })

  it('/projects keeps pagination when the current page is empty but projects exist', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse({
        page: 1,
        totalCount: 25,
        totalPages: 3,
      }))
      .mockResolvedValueOnce(projectsResponse({
        page: 2,
        totalCount: 25,
        totalPages: 3,
      }))
      .mockResolvedValueOnce(projectsResponse({
        items: [],
        page: 3,
        pageSize: 20,
        totalCount: 25,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectsResponse({
        page: 2,
        totalCount: 25,
        totalPages: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /next/i }))

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects?page=2&pageSize=20',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(screen.getByRole('button', { name: /next/i }))

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects?page=3&pageSize=20',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    expect(await screen.findByRole('heading', { name: /no projects on this page/i }))
      .toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /no projects yet/i }))
      .not.toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /project pagination/i }))
      .toHaveTextContent(/page 3 of 2 - 25 projects/i)

    fireEvent.click(screen.getByRole('button', { name: /previous/i }))

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects?page=2&pageSize=20',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/projects displays readable API errors and retries loading', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project service unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      .mockResolvedValueOnce(projectsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /project service unavailable/i,
    )

    fireEvent.click(screen.getByRole('button', { name: /try again/i }))

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()
  })

  it('/projects lets users choose how many projects display per page', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse({
        pageSize: 20,
        totalCount: 75,
        totalPages: 4,
      }))
      .mockResolvedValueOnce(projectsResponse({
        pageSize: 50,
        totalCount: 75,
        totalPages: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    expect(await screen.findByRole('button', { name: /launch roadmap/i }))
      .toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/items per page/i), {
      target: { value: '50' },
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects?page=1&pageSize=50',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(screen.getByLabelText(/items per page/i)).toHaveValue('50')
  })

  it('/projects opens project details in a drawer before navigating to the project', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectsResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects')

    const projectButton = await screen.findByRole('button', { name: /launch roadmap/i })
    fireEvent.click(projectButton)

    expect(await screen.findAllByText(/coordinate the launch milestones/i))
      .toHaveLength(2)
    const drawer = screen.getByRole('dialog', { name: /launch roadmap/i })
    expect(projectButton).toHaveAttribute('aria-pressed', 'true')
    expect(within(drawer).getByText(/start date/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/end date/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/created at/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/updated at/i)).toBeInTheDocument()
    expect(within(drawer).queryByText(/deactivated at/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/project name/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/project description/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^members$/i })).not.toBeInTheDocument()
    expect(within(drawer).getByRole('link', { name: /view details/i })).toHaveAttribute(
      'href',
      '/projects/11111111-1111-1111-1111-111111111111',
    )
    expect(within(drawer).getByRole('button', { name: /close project details/i })).toBeEnabled()

    expectDrawerReturnAction(drawer, 'Close project details')
    await waitFor(() => expect(within(drawer).getByRole('link', { name: /view details/i })).toHaveFocus())
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: /launch roadmap/i })).not.toBeInTheDocument()
    expect(projectButton).toHaveFocus()

    fireEvent.click(projectButton)
    const drawerClosedByButton = await screen.findByRole('dialog', { name: /launch roadmap/i })
    fireEvent.click(within(drawerClosedByButton).getByRole('button', { name: /close project details/i }))
    expect(screen.queryByRole('dialog', { name: /launch roadmap/i })).not.toBeInTheDocument()

    fireEvent.click(projectButton)
    const navigationDrawer = await screen.findByRole('dialog', { name: /launch roadmap/i })
    fireEvent.click(within(navigationDrawer).getByRole('link', { name: /view details/i }))

    expect(await screen.findByRole('heading', { name: /launch roadmap/i }))
      .toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /about this project/i })).not.toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^timeline$/i })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /project owner/i })).toBeInTheDocument()
    expect(screen.getByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getByText(/ada@example\.com/i)).toBeInTheDocument()
    expect(screen.getByText(/start date/i)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /back to projects/i })).toHaveAttribute(
      'href',
      '/projects',
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id clears stale project details when a new project load fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project not found.' },
          { status: 404, statusText: 'Not Found' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    expect(await screen.findByRole('heading', { name: /launch roadmap/i }))
      .toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /this project could not be loaded/i,
    )
    expect(screen.queryByRole('heading', { name: /launch roadmap/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByText(/coordinate the launch milestones/i))
      .not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/22222222-2222-2222-2222-222222222222',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it.each([
    { isOwner: true, isActive: true, isActiveMember: true, canViewHistory: true },
    { isOwner: true, isActive: false, isActiveMember: false, canViewHistory: true },
    { isOwner: false, isActive: true, isActiveMember: true, canViewHistory: true },
    { isOwner: false, isActive: true, isActiveMember: false, canViewHistory: false },
    { isOwner: false, isActive: false, isActiveMember: true, canViewHistory: false },
    { isOwner: false, isActive: false, isActiveMember: false, canViewHistory: false },
  ])('matches project history visibility to resource access: %j', async ({ canViewHistory, ...projectAccess }) => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse(projectAccess))
    if (canViewHistory) {
      fetcher.mockResolvedValueOnce(projectBoardsResponse())
        .mockResolvedValueOnce(projectMembersResponse())
    }
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects/11111111-1111-1111-1111-111111111111')
    const actions = await screen.findByRole('navigation', { name: 'Project actions' })
    expect(within(actions).getByRole('link', { name: 'Back to projects' })).toBeVisible()
    if (!canViewHistory) {
      expect(within(actions).queryByRole('button', { name: 'View project activity history' })).not.toBeInTheDocument()
      return
    }

    await screen.findByRole('list', { name: /project boards/i })
    await screen.findByRole('list', { name: /project members/i })
    fetcher.mockResolvedValueOnce(jsonResponse({ items: [], hasMore: false, nextCursor: null }))
    fireEvent.click(within(actions).getByRole('button', { name: 'View project activity history' }))
    expect(await screen.findByText('No activity yet.')).toBeVisible()
    expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('opens project and board history from their action rails using their scoped APIs', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects/11111111-1111-1111-1111-111111111111')
    const projectActions = await screen.findByRole('navigation', { name: 'Project actions' })
    await screen.findByRole('list', { name: /project boards/i })
    fetcher.mockResolvedValueOnce(jsonResponse({ items: [], hasMore: false, nextCursor: null }))
    fireEvent.click(within(projectActions).getByRole('button', { name: 'View project activity history' }))
    await screen.findByText('No activity yet.')
    expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
    fireEvent.click(screen.getByRole('button', { name: 'Close activity history' }))
    fetcher.mockResolvedValueOnce(boardDetailsResponse())
    fireEvent.click(within(screen.getByRole('list', { name: /project boards/i })).getByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const history = await within(drawer).findByRole('button', { name: 'View board activity history' })
    fetcher.mockResolvedValueOnce(jsonResponse({ items: [], hasMore: false, nextCursor: null }))
    fireEvent.click(history)
    await screen.findByText('No activity yet.')
    expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: 'Activity History' })).not.toBeInTheDocument()
    expect(drawer).toBeInTheDocument()
  })

  it('/projects/:id shows a loading state while project details are loading', async () => {
    let resolveProject!: (response: Response) => void
    const projectPromise = new Promise<Response>((resolve) => {
      resolveProject = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockReturnValueOnce(projectPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/loading project/i)).toBeInTheDocument()

    await act(async () => {
      resolveProject(projectDetailsResponse())
      await projectPromise
    })

    expect(await screen.findByRole('heading', { name: /launch roadmap/i }))
      .toBeInTheDocument()
  })

  it('/projects/:id shows boards with status, metadata, and action rail section links', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    const { container } = renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i })
    expect(within(boardList).getByText(/delivery board/i)).toBeInTheDocument()
    expect(within(boardList).getByText(/retrospective board/i)).toBeInTheDocument()
    expect(within(boardList).getByText(/in progress/i)).toBeInTheDocument()
    expect(within(boardList).queryByText(/not started/i)).not.toBeInTheDocument()
    expect(within(boardList).getByText(/^12 tasks$/i)).toBeInTheDocument()
    expect(within(boardList).getByText(/^1 task$/i)).toBeInTheDocument()
    expect(within(boardList).getAllByText(/^active$/i).length).toBeGreaterThan(0)
    expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    const overviewNavLink = screen.getByRole('link', { name: /go to project overview/i })
    const memberNavLink = screen.getByRole('link', { name: /go to member section/i })
    const boardNavLink = screen.getByRole('link', { name: /go to board section/i })
    const actionRail = screen.getByRole('navigation', { name: /project actions/i })

    expect(overviewNavLink).toHaveAttribute(
      'href',
      '#project-details-top',
    )
    expect(memberNavLink).toHaveAttribute(
      'href',
      '#project-members-section',
    )
    expect(boardNavLink).toHaveAttribute(
      'href',
      '#project-boards-section',
    )
    expect(overviewNavLink).toHaveClass('project-side-action-page-nav')
    expect(memberNavLink).toHaveClass('project-side-action-page-nav')
    expect(boardNavLink).toHaveClass('project-side-action-page-nav')
    const projectEdit = within(actionRail).getByRole('link', { name: 'Edit project' })
    const projectHistory = within(actionRail).getByRole('button', { name: 'View project activity history' })
    expect(projectEdit).toBeVisible()
    expect(projectHistory).toBeVisible()
    expect(projectHistory.previousElementSibling).toHaveClass('project-side-action-separator')
    expect(projectHistory.nextElementSibling).toHaveClass('project-side-action-separator')
    expect(projectHistory.nextElementSibling?.nextElementSibling).toBe(within(actionRail).getByRole('link', { name: 'Back to projects' }))
    expect(projectEdit.compareDocumentPosition(projectHistory) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(within(actionRail).getByRole('button', { name: /create board/i }))
      .toHaveClass('project-side-action')
    const pageNavLabels = Array.from(
      container.querySelectorAll<HTMLAnchorElement>('.project-side-action-page-nav'),
      link => link.getAttribute('aria-label'),
    )
    expect(pageNavLabels).toEqual([
      'Go to project overview',
      'Go to board section',
      'Go to member section',
    ])
    expect(
      container.querySelectorAll('.project-side-actions .project-side-action-separator'),
    ).toHaveLength(3)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/project-list?page=1&pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id links project boards to the board workspace page', async () => {
    const scrollTo = vi.fn()
    vi.stubGlobal('scrollTo', scrollTo)
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse())
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([
        {
          id: 'task-two',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          columnId: 'column-doing',
          statusId: 'status-progress',
          title: 'Review launch checklist',
          assigneeUserId: null,
          order: 1,
          dueDate: '2026-05-20T00:00:00Z',
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRouteWithPathProbe('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i }, { timeout: 5000 })
    expect(within(boardList).queryByRole('link', { name: /open board/i })).not.toBeInTheDocument()
    fireEvent.click(within(boardList).getByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expectDrawerReturnAction(drawer, 'Close board details')
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(boardActions).getByRole('link', { name: /open board/i }))

    expect(await screen.findByRole('heading', { name: /delivery board/i, level: 1 })).toBeInTheDocument()
    expect(screen.getByLabelText(/current path/i)).toHaveTextContent(
      '/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    )
    expect(scrollTo).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'auto' })
    expect(await screen.findByRole('heading', { name: /^todo$/i })).toBeInTheDocument()
  })

  it.each(['Finished', 'Overdue'])('shows the board finished date only for Finished boards (%s)', async status => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ status, finishedAt: '2026-10-13T01:00:00Z' }))
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects/11111111-1111-1111-1111-111111111111')
    const boardList = await screen.findByRole('list', { name: /project boards/i })
    fireEvent.click(within(boardList).getByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    await waitFor(() => expect(within(drawer).getByText('Coordinate delivery tasks.')).toBeInTheDocument())
    expect(within(drawer).queryByText('Finished at') !== null).toBe(status === 'Finished')
    expect(within(drawer).getAllByText(status).length).toBeGreaterThan(0)
    if (status === 'Finished') {
      expect(within(drawer).getByText(new Date('2026-10-13T01:00:00Z').toLocaleString())).toBeInTheDocument()
      expect(within(drawer).queryByText('Overdue')).not.toBeInTheDocument()
      expect(drawer.querySelector('.board-status-finished')).toBeInTheDocument()
      expect(drawer.querySelector('.board-status-overdue')).not.toBeInTheDocument()
    }
  })

  it('/projects/:id closes the board drawer with Escape', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i })
    fireEvent.click(within(boardList).getByRole('button', { name: /delivery board/i }))

    expect(await screen.findByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.keyDown(document, { key: 'Escape' })

    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
  })

  it.each(['reconnected', 'change'] as const)('preserves a task draft during a %s board refresh', async reason => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)
    const boardId = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
    renderRoute(`/projects/11111111-1111-1111-1111-111111111111/boards/${boardId}`)
    await screen.findByRole('region', { name: /board columns/i })
    fireEvent.click(screen.getByRole('button', { name: /^add task$/i }))
    const dialog = screen.getByRole('dialog', { name: /create task/i })
    fireEvent.change(within(dialog).getByLabelText(/task title/i), { target: { value: 'Unsaved task draft' } })
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(8))
    await act(async () => realtime.invalidate?.(reason === 'reconnected'
      ? { reason, boardId }
      : { reason, notification: { eventId: 'refresh-event', boardId, resourceType: 'task', resourceId: null, changeType: 'updated', occurredAt: '2026-10-07T00:00:00Z' } }))
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(13))
    expect(screen.getByRole('dialog', { name: /create task/i })).toBe(dialog)
    expect(within(dialog).getByLabelText(/task title/i)).toHaveValue('Unsaved task draft')
  })

  it.each(['subscription-unavailable', 'reconnected'] as const)('clears protected board content when a %s reload is denied by REST', async reason => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse())
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockImplementation(() => Promise.resolve(jsonResponse({ title: 'Not found', status: 404 }, { status: 404 })))
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')
    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    await act(async () => realtime.invalidate?.({ reason, boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa' }))
    await waitFor(() => expect(screen.queryByRole('heading', { name: /delivery board/i })).not.toBeInTheDocument())
    expect(await screen.findByText('This board could not be loaded.')).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId shows columns and tasks in a full board workspace', async () => {
    const longStatusName = 'Ready for final stakeholder validation and approval'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse())
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 1,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
        },
        {
          id: 'column-done',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Done',
          order: 3,
          version: 1,
        },
      ]))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: longStatusName,
          version: 1,
          isActive: true,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: true,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([
        {
          id: 'task-two',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          columnId: 'column-doing',
          statusId: 'status-progress',
          title: 'Review launch checklist',
          assigneeUserId: null,
          order: 1,
          dueDate: '2099-05-20T00:00:00Z',
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    expect(screen.queryByText(/coordinate delivery tasks/i)).not.toBeInTheDocument()
    const board = screen.getByRole('region', { name: /board columns/i })
    Object.defineProperty(board, 'scrollWidth', { configurable: true, value: 1800 })
    Object.defineProperty(board, 'clientWidth', { configurable: true, value: 1000 })
    board.scrollLeft = 0
    fireEvent.wheel(board, { deltaY: 120 })
    expect(board.scrollLeft).toBe(120)
    fireEvent.wheel(board, { deltaX: 40, deltaY: 120 })
    expect(board.scrollLeft).toBe(160)
    Object.defineProperty(board, 'scrollWidth', { configurable: true, value: 1000 })
    fireEvent.wheel(board, { deltaY: 120 })
    expect(board.scrollLeft).toBe(160)
    const todoColumn = within(board).getByRole('region', { name: /todo/i })
    const doingColumn = within(board).getByRole('region', { name: /doing/i })
    const doneColumn = within(board).getByRole('region', { name: /done/i })
    expect(within(todoColumn).getByRole('heading', { name: /^todo$/i })).toBeInTheDocument()
    expect(within(doingColumn).getByRole('heading', { name: /^doing$/i })).toBeInTheDocument()
    expect(within(doneColumn).getByRole('heading', { name: /^done$/i })).toBeInTheDocument()
    const todoTask = within(todoColumn).getByRole('article', { name: /draft launch plan/i })
    const expectedDueDate = new Date('2026-05-15T00:00:00Z').toLocaleDateString(undefined, { timeZone: 'UTC' })
    const statusBadge = within(todoTask).getByTitle(longStatusName)
    expect(statusBadge).toHaveTextContent(longStatusName)
    expect(getComputedStyle(statusBadge)).toMatchObject({
      justifySelf: 'start',
      overflow: 'hidden',
      textOverflow: 'ellipsis',
      whiteSpace: 'nowrap',
      width: 'fit-content',
    })
    expect(todoTask).toHaveTextContent(expectedDueDate)
    expect(todoTask).not.toHaveTextContent(/overdue/i)
    expect(within(todoTask).getByRole('button', {
      name: `Open Draft launch plan details. Status: ${longStatusName}. Overdue, due ${expectedDueDate}.`,
    })).toBeInTheDocument()
    expect(todoTask.querySelector('.board-task-due-state')).not.toHaveTextContent(/[!✓]/)
    expect(within(todoTask).getByLabelText(/task status and schedule/i)).toBeInTheDocument()
    expect(within(todoColumn).queryByRole('article', { name: /review launch checklist/i })).not.toBeInTheDocument()
    const doingTask = within(doingColumn).getByRole('article', { name: /review launch checklist/i })
    expect(doingTask).toHaveTextContent(/in progress/i)
    expect(doingTask.querySelector('.board-task-due-state')).not.toHaveTextContent(/[!✓]/)
    expect(within(doingColumn).queryByRole('article', { name: /draft launch plan/i })).not.toBeInTheDocument()
    expect(within(doneColumn).getByText(/no tasks in this column yet/i)).toBeInTheDocument()
    expect(within(doneColumn).getByText(/tasks moved into this stage will appear here/i)).toBeInTheDocument()
    expect(within(doneColumn).queryByRole('article')).not.toBeInTheDocument()
    expect(document.querySelector('.board-column-edge-indicator')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: /back to project/i })).toHaveAttribute(
      'href',
      '/projects/11111111-1111-1111-1111-111111111111',
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/workspace-summary',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks?columnId=column-todo',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks?columnId=column-done',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:projectId/boards/:boardId opens full task details once without exposing edit to read-only users', async () => {
    const longDescription = Array.from(
      { length: 20 },
      (_, index) => `Release workstream ${index + 1} includes planning, implementation, validation, and stakeholder sign-off.`,
    ).join(' ')
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse())
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ description: longDescription }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    expect(screen.getByRole('article', { name: /draft launch plan/i })).toHaveAttribute('draggable', 'false')
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })

    expect(within(drawer).getByText(longDescription).closest('.task-description-collapsed')).not.toBeNull()
    fireEvent.click(within(drawer).getByRole('button', { name: 'See more' }))
    expect(within(drawer).getByText(longDescription).closest('.task-description-collapsed')).toBeNull()
    expect(within(drawer).getByText(/^todo$/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/ada owner/i)).toBeInTheDocument()
    expect(within(drawer).getByRole('region', { name: 'Comments' })).toBeInTheDocument()
    expect(await within(drawer).findByText('No comments yet.')).toBeInTheDocument()
    expect(getComputedStyle(drawer.querySelector('.task-details-drawer-content')!).gridAutoRows).toBe('max-content')
    expect(within(drawer).queryByRole('button', { name: /edit task/i })).not.toBeInTheDocument()
    expectDrawerReturnAction(drawer, 'Close task details')
    expect(drawer.querySelector('.task-details-drawer-content')).toHaveClass('has-action-rail')
    fetcher.mockResolvedValueOnce(jsonResponse({ items: [], hasMore: false, nextCursor: null }))
    fireEvent.click(within(drawer).getByRole('button', { name: 'View task activity history' }))
    await screen.findByText('No activity yet.')
    expect(fetcher).toHaveBeenLastCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one/activities?pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(drawer).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one'))).toHaveLength(1)
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: /draft launch plan/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId keeps deletion recovery visible when refreshing columns fails', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
    const confirmation = within(drawer).getByRole('alertdialog', { name: /permanently delete task/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /delete permanently/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(
      /task permanently deleted\. refresh columns to see the latest board state/i,
    )
    expect(screen.getByRole('article', { name: /draft launch plan/i })).toBeInTheDocument()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh columns/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /draft launch plan/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('article', { name: /draft launch plan/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one?version=3',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/projects/:projectId/boards/:boardId reports column lifecycle success when its refresh fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardTaskDetailsResponse())
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
          isActive: true,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /deactivate/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /column deactivated\. refresh columns to see the latest board state/i,
    )
    screen.getAllByRole('button', { name: /add task/i }).forEach(button => {
      expect(button).toBeDisabled()
    })
    screen.getAllByRole('button', { name: /add column/i }).forEach(button => {
      expect(button).toBeDisabled()
    })
    expect(todoColumn).toHaveAttribute('draggable', 'false')
    expect(screen.getByRole('article', { name: /draft launch plan/i })).toHaveAttribute('draggable', 'false')
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const taskDrawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    expect(within(taskDrawer).getByRole('button', { name: /edit task/i })).toBeDisabled()
    fireEvent.click(within(taskDrawer).getByRole('button', { name: /close task details/i }))

    fireEvent.click(screen.getByRole('button', { name: /refresh columns/i }))

    await waitFor(() => {
      expect(within(todoColumn as HTMLElement).getByText(/^inactive$/i)).toBeInTheDocument()
    })
    expect(screen.getAllByRole('button', { name: /add column/i })[0]).toBeEnabled()
    expect(todoColumn).toHaveAttribute('draggable', 'true')
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns/column-todo/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId closes an open task form when columns become stale', async () => {
    let resolveColumnRefresh!: (response: Response) => void
    const columnRefresh = new Promise<Response>((resolve) => {
      resolveColumnRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockReturnValueOnce(columnRefresh)
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /deactivate/i }))

    await waitFor(() => {
      expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns'))).toHaveLength(2)
    })
    fireEvent.click(screen.getAllByRole('button', { name: /^add task$/i })[0])
    expect(await screen.findByRole('dialog', { name: /create task/i })).toBeInTheDocument()

    await act(async () => {
      resolveColumnRefresh(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      await columnRefresh
    })

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /column deactivated\. refresh columns to see the latest board state/i,
    )
    expect(screen.queryByRole('dialog', { name: /create task/i })).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url, options]) => (
      String(url).endsWith('/tasks') && options?.method === 'POST'
    ))).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId reports status lifecycle success when its refresh fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Statuses could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 2,
          isActive: false,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: true,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      /status deactivated\. refresh statuses to see the latest board state/i,
    )
    const closeStatusManagement = within(dialog).getByRole('button', { name: /close status management/i })
    expect(closeStatusManagement).toBeDisabled()
    fireEvent.click(closeStatusManagement)
    expect(screen.getByRole('dialog', { name: /board statuses/i })).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /refresh statuses/i }))

    await waitFor(() => {
      expect(within(openItem as HTMLElement).getByText(/^inactive$/i)).toBeInTheDocument()
    })
    expect(closeStatusManagement).toBeEnabled()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/statuses/status-open/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId refreshes task details after lifecycle partial success', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 4,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false, version: 4 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /deactivate task/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(
      /task deactivated\. refresh columns to see the latest board state/i,
    )
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one'))).toHaveLength(1)

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh columns/i }))

    expect(await within(drawer).findByRole('button', { name: /reactivate task/i })).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)
  })

  it.each([
    'Column was modified by another user.',
    'Column is already inactive.',
  ])('/projects/:projectId/boards/:boardId refreshes a stale column after a lifecycle conflict: %s', async (conflictMessage) => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: conflictMessage },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
          isActive: true,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /deactivate/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(conflictMessage)
    expect(within(todoColumn as HTMLElement).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns/column-todo/active-state'))).toHaveLength(1)
  })

  it.each([
    'Status was modified by another user.',
    'Status is already inactive.',
  ])('/projects/:projectId/boards/:boardId refreshes a stale status after a lifecycle conflict: %s', async (conflictMessage) => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: conflictMessage },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 2,
          isActive: false,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: true,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(conflictMessage)
    expect(within(openItem as HTMLElement).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/statuses/status-open/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId refreshes stale task state after a lifecycle conflict', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 4,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ version: 4, isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /deactivate task/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(/task was modified by another user/i)
    expect(await within(drawer).findByRole('button', { name: /reactivate task/i })).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId requires manual column refresh when lifecycle conflict recovery fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Column was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /deactivate/i }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent(/column was modified by another user/i)
    expect(alert).toHaveTextContent(/refresh columns before trying again/i)
    expect(screen.getByRole('button', { name: /^refresh columns$/i })).toBeInTheDocument()
    screen.getAllByRole('button', { name: /add (column|task)/i }).forEach(button => {
      expect(button).toBeDisabled()
    })
    expect(todoColumn).toHaveAttribute('draggable', 'false')
  })

  it('/projects/:projectId/boards/:boardId locks status management when lifecycle conflict recovery fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Status was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Statuses could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i }))

    const alert = await within(dialog).findByRole('alert')
    expect(alert).toHaveTextContent(/status was modified by another user/i)
    expect(alert).toHaveTextContent(/refresh statuses before trying again/i)
    expect(within(dialog).getByRole('button', { name: /^refresh statuses$/i })).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeDisabled()
    expect(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i })).toBeDisabled()
  })

  it('/projects/:projectId/boards/:boardId requires manual column refresh when task lifecycle conflict recovery fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ version: 4, isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /deactivate task/i }))

    const alert = await within(drawer).findByRole('alert')
    expect(alert).toHaveTextContent(/task was modified by another user/i)
    expect(within(drawer).getByRole('button', { name: /^refresh columns$/i })).toBeInTheDocument()
    expect(await within(drawer).findByRole('button', { name: /reactivate task/i })).toBeDisabled()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId submits a column lifecycle change only once while pending', async () => {
    let resolveLifecycleRequest!: (response: Response) => void
    const lifecycleRequest = new Promise<Response>((resolve) => {
      resolveLifecycleRequest = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockReturnValueOnce(lifecycleRequest)
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
          isActive: true,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    const moreActionsButton = within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i })
    fireEvent.click(moreActionsButton)
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /deactivate/i }))

    await waitFor(() => expect(moreActionsButton).toBeDisabled())
    fireEvent.click(moreActionsButton)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns/column-todo/active-state'))).toHaveLength(1)

    await act(async () => {
      resolveLifecycleRequest(new Response(null, { status: 204 }))
      await lifecycleRequest
    })

    expect(await screen.findByText(/column deactivated/i)).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId submits a status lifecycle change only once while pending', async () => {
    let resolveLifecycleRequest!: (response: Response) => void
    const lifecycleRequest = new Promise<Response>((resolve) => {
      resolveLifecycleRequest = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockReturnValueOnce(lifecycleRequest)
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 2,
          isActive: false,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: true,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    const deactivateButton = within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i })
    fireEvent.click(deactivateButton)

    await waitFor(() => expect(deactivateButton).toBeDisabled())
    expect(within(openItem as HTMLElement).getByRole('button', { name: /^edit$/i })).toBeDisabled()
    fireEvent.click(deactivateButton)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/statuses/status-open/active-state'))).toHaveLength(1)

    await act(async () => {
      resolveLifecycleRequest(new Response(null, { status: 204 }))
      await lifecycleRequest
    })

    expect(await within(dialog).findByText(/status deactivated/i)).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId blocks status lifecycle changes while edit or delete state is open', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 1,
          isActive: true,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 2,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    const progressItem = within(dialog).getByText(/^in progress$/i).closest('article')
    expect(openItem).not.toBeNull()
    expect(progressItem).not.toBeNull()

    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    expect(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i })).toBeDisabled()
    expect(within(progressItem as HTMLElement).getByRole('button', { name: /reactivate/i })).toBeDisabled()

    fireEvent.click(within(dialog).getByRole('button', { name: /cancel edit/i }))
    fireEvent.click(within(progressItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    expect(within(openItem as HTMLElement).getByRole('button', { name: /deactivate/i })).toBeDisabled()
    expect(within(progressItem as HTMLElement).getByRole('button', { name: /reactivate/i })).toBeDisabled()
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/active-state'))).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId submits a task lifecycle change only once while pending', async () => {
    let resolveLifecycleRequest!: (response: Response) => void
    const lifecycleRequest = new Promise<Response>((resolve) => {
      resolveLifecycleRequest = resolve
    })
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 4,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse())
      .mockReturnValueOnce(lifecycleRequest)
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false, version: 4 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    const deactivateButton = within(drawer).getByRole('button', { name: /deactivate task/i })
    fireEvent.click(deactivateButton)

    await waitFor(() => expect(deactivateButton).toBeDisabled())
    expect(within(drawer).getByRole('button', { name: /edit task/i })).toBeDisabled()
    fireEvent.click(deactivateButton)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)

    await act(async () => {
      resolveLifecycleRequest(new Response(null, { status: 204 }))
      await lifecycleRequest
    })

    expect(await within(drawer).findByRole('button', { name: /reactivate task/i })).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId locks task deletion confirmation while reactivation is pending', async () => {
    let resolveLifecycleRequest!: (response: Response) => void
    const lifecycleRequest = new Promise<Response>((resolve) => {
      resolveLifecycleRequest = resolve
    })
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockReturnValueOnce(lifecycleRequest)
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: true, version: 4 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
    const confirmation = within(drawer).getByRole('alertdialog', { name: /permanently delete task/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /reactivate task/i }))

    await waitFor(() => {
      expect(within(confirmation).getByRole('button', { name: /delete permanently/i })).toBeDisabled()
      expect(within(confirmation).getByRole('button', { name: /^cancel$/i })).toBeDisabled()
    })
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/tasks/task-one?version='))).toHaveLength(0)

    await act(async () => {
      resolveLifecycleRequest(new Response(null, { status: 204 }))
      await lifecycleRequest
    })

    expect(await within(drawer).findByRole('button', { name: /deactivate task/i })).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId explains inactive parents that block task reactivation', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })

    expect(within(drawer).getByRole('button', { name: /reactivate task/i })).toBeDisabled()
    expect(within(drawer).getByRole('note')).toHaveTextContent(
      /task cannot be reactivated until its status is active/i,
    )
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId refreshes a stale column after rejected task reactivation', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task cannot be reactivated while its column is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
          isActive: true,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /reactivate task/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(
      /task cannot be reactivated while its column is inactive/i,
    )
    expect(within(drawer).getByRole('button', { name: /reactivate task/i })).toBeDisabled()
    expect(within(drawer).getByRole('note')).toHaveTextContent(/column is active/i)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId refreshes a stale status after rejected task reactivation', async () => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task cannot be reactivated while its status is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /reactivate task/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(
      /task cannot be reactivated while its status is inactive/i,
    )
    expect(within(drawer).getByRole('button', { name: /reactivate task/i })).toBeDisabled()
    expect(within(drawer).getByRole('note')).toHaveTextContent(/status is active/i)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one/active-state'))).toHaveLength(1)
  })

  it.each([
    {
      conflictMessage: 'Task must be inactive before it can be permanently deleted.',
      refreshedIsActive: true,
      refreshedVersion: 4,
    },
    {
      conflictMessage: 'Task was modified by another user.',
      refreshedIsActive: false,
      refreshedVersion: 4,
    },
    {
      conflictMessage: 'Tasks with comments or replies cannot be permanently deleted.',
      refreshedIsActive: false,
      refreshedVersion: 4,
    },
    {
      conflictMessage: 'Tasks with significant activity history cannot be permanently deleted.',
      refreshedIsActive: false,
      refreshedVersion: 4,
    },
  ])('/projects/:projectId/boards/:boardId refreshes task state after rejected permanent deletion: $conflictMessage', async ({
    conflictMessage,
    refreshedIsActive,
    refreshedVersion,
  }) => {
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const refreshedTask = {
      ...inactiveTask,
      version: refreshedVersion,
      isActive: refreshedIsActive,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockResolvedValueOnce(jsonResponse(
        { error: conflictMessage },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([refreshedTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        isActive: refreshedIsActive,
        version: refreshedVersion,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
    fireEvent.click(within(drawer).getByRole('button', { name: /delete permanently/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(conflictMessage)
    expect(within(drawer).queryByRole('alertdialog', { name: /permanently delete task/i })).not.toBeInTheDocument()

    if (refreshedIsActive) {
      expect(within(drawer).getByRole('button', { name: /deactivate task/i })).toBeInTheDocument()
      expect(within(drawer).queryByRole('button', { name: /permanently delete task/i })).not.toBeInTheDocument()
    } else {
      fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
      fireEvent.click(within(drawer).getByRole('button', { name: /delete permanently/i }))
      await waitFor(() => {
        expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/tasks/task-one?version=4'))).toHaveLength(1)
      })
    }
  })

  it('/projects/:projectId/boards/:boardId preserves task details through failed deletion recovery and a delayed retry', async () => {
    let rejectRecovery!: (error: Error) => void
    const recoveryRequest = new Promise<Response>((_, reject) => { rejectRecovery = reject })
    let resolveRetry!: (response: Response) => void
    const retryRequest = new Promise<Response>(resolve => { resolveRetry = resolve })
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
      .mockReturnValueOnce(recoveryRequest)
      .mockReturnValueOnce(retryRequest)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    const description = within(drawer).getByRole('region', { name: 'Description' })
    const comments = within(drawer).getByRole('region', { name: 'Comments' })
    fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
    fireEvent.click(within(drawer).getByRole('button', { name: /delete permanently/i }))

    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(10))
    expect(within(drawer).getByRole('region', { name: 'Description' })).toBe(description)
    expect(within(drawer).getByRole('region', { name: 'Comments' })).toBe(comments)
    expect(within(drawer).queryByText('Loading task...')).not.toBeInTheDocument()
    expect(within(drawer).getByRole('button', { name: /deleting/i })).toBeDisabled()

    await act(async () => { rejectRecovery(new TypeError('Failed to fetch')); await recoveryRequest.catch(() => {}) })
    const alert = await within(drawer).findByRole('alert')
    expect(alert).toHaveTextContent('Unable to reach KanbanCore. Please try again.')
    expect(within(drawer).queryByText('Task unavailable')).not.toBeInTheDocument()
    expect(within(drawer).getByRole('region', { name: 'Description' })).toBe(description)
    expect(within(drawer).getByRole('region', { name: 'Comments' })).toBe(comments)
    expect(within(drawer).getByRole('button', { name: /permanently delete task/i })).toBeDisabled()
    expect(within(drawer).getByRole('button', { name: /reactivate task/i })).toBeDisabled()

    const refreshButton = within(alert).getByRole('button', { name: 'Refresh task' })
    refreshButton.focus()
    fireEvent.click(refreshButton)
    expect(refreshButton).toHaveTextContent('Refreshing task...')
    expect(refreshButton).toBeDisabled()
    expect(refreshButton).toHaveFocus()
    expect(within(drawer).getByRole('region', { name: 'Description' })).toBe(description)
    expect(within(drawer).getByRole('region', { name: 'Comments' })).toBe(comments)

    await act(async () => {
      resolveRetry(boardTaskDetailsResponse({ isActive: true, version: 4 }))
      await retryRequest
    })
    expect(within(drawer).queryByRole('alert')).not.toBeInTheDocument()
    expect(within(drawer).getByRole('button', { name: /deactivate task/i })).toBeEnabled()
    expect(within(drawer).queryByRole('button', { name: /permanently delete task/i })).not.toBeInTheDocument()
    expect(within(drawer).getByRole('region', { name: 'Description' })).toBe(description)
  })

  it('/projects/:projectId/boards/:boardId submits permanent task deletion only once while pending', async () => {
    let resolveDeleteRequest!: (response: Response) => void
    const deleteRequest = new Promise<Response>((resolve) => {
      resolveDeleteRequest = resolve
    })
    const inactiveTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 3,
      isActive: false,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([inactiveTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ isActive: false }))
      .mockReturnValueOnce(deleteRequest)
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /permanently delete task/i }))
    const confirmation = within(drawer).getByRole('alertdialog', { name: /permanently delete task/i })
    const deleteButton = within(confirmation).getByRole('button', { name: /delete permanently/i })
    fireEvent.click(deleteButton)

    expect(await within(confirmation).findByRole('button', { name: /deleting/i })).toBeDisabled()
    fireEvent.click(within(confirmation).getByRole('button', { name: /deleting/i }))
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/tasks/task-one?version=3'))).toHaveLength(1)

    await act(async () => {
      resolveDeleteRequest(new Response(null, { status: 204 }))
      await deleteRequest
    })

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /draft launch plan/i })).not.toBeInTheDocument()
    })
  })

  it('/projects/:projectId/boards/:boardId explains why an inactive column cannot accept a task drop', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 1,
          isActive: true,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 2,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    const taskCard = screen.getByRole('article', { name: /draft launch plan/i })
    const doingLane = screen.getByRole('region', { name: /doing/i })
    expect(within(doingLane).getByText(/this column is inactive and cannot accept tasks/i)).toBeInTheDocument()
    expect(within(doingLane).queryByText(/tasks moved into this stage will appear here/i)).not.toBeInTheDocument()
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'task-one'),
      setData: vi.fn(),
    }

    fireEvent.dragStart(taskCard, { dataTransfer })
    fireEvent.dragOver(doingLane, { dataTransfer })

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /task cannot be moved to doing because the column is inactive/i,
    )
    expect(dataTransfer.dropEffect).toBe('none')
    expect(doingLane).not.toHaveClass('is-task-drop-target')
    expect(fetcher.mock.calls.filter(([, options]) => options?.method === 'PATCH')).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId moves a task to another column by drag and drop', async () => {
    const movedTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-doing',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 8,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([movedTask]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    const taskCard = screen.getByRole('article', { name: /draft launch plan/i })
    const doingLane = screen.getByRole('region', { name: /doing/i })
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'task-one'),
      setData: vi.fn(),
    }

    expect(taskCard).toHaveAttribute('draggable', 'true')
    fireEvent.dragStart(taskCard, { dataTransfer })
    fireEvent.dragOver(doingLane, { dataTransfer })
    expect(doingLane).toHaveClass('is-task-drop-target')
    fireEvent.drop(doingLane, { dataTransfer })

    expect(await screen.findByText(/task moved to doing/i)).toBeInTheDocument()
    expect(within(doingLane).getByRole('article', { name: /draft launch plan/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one/position',
      expect.objectContaining({
        method: 'PATCH',
        body: JSON.stringify({
          order: 1,
          targetColumnId: 'column-doing',
          version: 3,
        }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId rejects a stale drag move and refreshes the other tab movement', async () => {
    const concurrentlyMovedTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-doing',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2026-05-15T00:00:00Z',
      version: 4,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([concurrentlyMovedTask]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    const taskCard = screen.getByRole('article', { name: /draft launch plan/i })
    const doingLane = screen.getByRole('region', { name: /doing/i })
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'task-one'),
      setData: vi.fn(),
    }

    fireEvent.dragStart(taskCard, { dataTransfer })
    fireEvent.dragOver(doingLane, { dataTransfer })
    fireEvent.drop(doingLane, { dataTransfer })

    expect(await screen.findByRole('alert')).toHaveTextContent(/task was modified by another user/i)
    expect(within(doingLane).getByRole('article', { name: /draft launch plan/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one/position',
      expect.objectContaining({
        body: JSON.stringify({
          order: 1,
          targetColumnId: 'column-doing',
          version: 3,
        }),
      }),
    )
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-one'))).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId lets members move tasks away from an inactive status', async () => {
    const statuses = [
      {
        id: 'status-open',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Open',
        version: 2,
        isActive: false,
      },
      {
        id: 'status-progress',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'In Progress',
        version: 1,
        isActive: true,
      },
    ]
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse(statuses))
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([{
        id: 'task-one',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        columnId: 'column-todo',
        statusId: 'status-progress',
        title: 'Draft launch plan',
        assigneeUserId: 'owner-user',
        assigneeDisplayName: 'Ada Owner',
        assigneeUserName: 'ada-owner',
        order: 1,
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
        isActive: true,
      }]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        statusId: 'status-progress',
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(screen.getByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    expect(within(drawer).getByText(/^open$/i)).toBeInTheDocument()
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))

    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    const statusDropdown = within(editDrawer).getByLabelText(/status/i)
    expect(statusDropdown).toHaveTextContent(/in progress/i)
    fireEvent.click(statusDropdown)
    expect(within(editDrawer).queryByRole('option', { name: /^open$/i })).not.toBeInTheDocument()
    expect(within(editDrawer).getByRole('option', { name: /^in progress$/i })).toBeInTheDocument()
    fireEvent.click(within(editDrawer).getByRole('option', { name: /^in progress$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task updated\.$/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one',
      expect.objectContaining({
        method: 'PUT',
        body: JSON.stringify({
          assigneeUserId: 'owner-user',
          description: 'Coordinate the complete launch plan across product and operations.',
          dueDate: '2099-01-01T09:30:00.000Z',
          statusId: 'status-progress',
          title: 'Draft launch plan',
          version: 3,
        }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId offers task editing to active members from the details drawer', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        statusId: 'status-review',
        dueDate: '2099-02-01T09:30:00.000Z',
      }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'No changes detected.' },
        { status: 400, statusText: 'Bad Request' },
      ))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        statusId: 'status-review',
        title: 'Updated launch plan',
        dueDate: '2099-01-01T00:00:00Z',
        version: 4,
      }))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([{
        id: 'task-one',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        columnId: 'column-doing',
        statusId: 'status-review',
        title: 'Updated launch plan',
        assigneeUserId: 'owner-user',
        assigneeDisplayName: 'Ada Owner',
        assigneeUserName: 'ada-owner',
        order: 1,
        dueDate: '2099-01-01T00:00:00.000Z',
      }]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        columnId: 'column-doing',
        statusId: 'status-review',
        title: 'Updated launch plan',
        dueDate: '2099-01-01T00:00:00Z',
        version: 5,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    expect(drawer.querySelector('.task-details-drawer-content')).toHaveClass('has-action-rail')
    const taskEdit = within(drawer).getByRole('button', { name: 'Edit task' })
    const taskHistory = within(drawer).getByRole('button', { name: 'View task activity history' })
    expect(taskEdit).toBeVisible()
    expect(taskHistory).toBeVisible()
    expect(taskEdit.compareDocumentPosition(taskHistory) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))

    const editDialog = await screen.findByRole('dialog', { name: /edit task/i })
    expect(editDialog.querySelector('form')).toHaveClass('board-drawer-form', 'task-drawer-form')
    expect(within(editDialog).getByLabelText(/task title/i).closest('.project-drawer-card')).toHaveClass('board-drawer-edit-card')
    expect(within(editDialog).getByLabelText(/column/i).closest('.project-drawer-card')).toHaveClass('task-drawer-edit-grid')
    expect(within(editDialog).getByLabelText(/task title/i)).toHaveValue('Draft launch plan')
    expect(within(editDialog).getByLabelText(/description/i)).toHaveValue('Coordinate the complete launch plan across product and operations.')
    expect(screen.queryByText(/no changes detected/i)).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
    fireEvent.click(within(editDialog).getByRole('button', { name: 'Cancel task changes' }))
    expect(await screen.findByRole('dialog', { name: /draft launch plan/i })).toBeInTheDocument()
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const reopenedEditDialog = await screen.findByRole('dialog', { name: /edit task/i })
    expect(screen.queryByText(/no changes detected/i)).not.toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/members?'))).toHaveLength(2)
    })
    fireEvent.click(within(reopenedEditDialog).getByRole('button', { name: /confirm task changes/i }))
    expect(await within(reopenedEditDialog).findByRole('alert')).toHaveTextContent(/no changes detected/i)
    expect(fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
    fireEvent.click(within(reopenedEditDialog).getByRole('button', { name: /cancel task changes/i }))
    fireEvent.click(within(reopenedEditDialog).getByRole('button', { name: /edit task/i }))
    expect(screen.queryByText(/no changes detected/i)).not.toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/members?'))).toHaveLength(3)
    })
    fireEvent.change(within(reopenedEditDialog).getByLabelText(/task title/i), { target: { value: 'Temporary title' } })
    expect(within(reopenedEditDialog).queryByText(/no changes detected/i)).not.toBeInTheDocument()
    fireEvent.change(within(reopenedEditDialog).getByLabelText(/task title/i), { target: { value: 'Draft launch plan' } })
    expect(within(reopenedEditDialog).queryByText(/no changes detected/i)).not.toBeInTheDocument()
    const assigneeSearch = within(reopenedEditDialog).getByRole('combobox', { name: /assignee/i })
    fireEvent.focus(assigneeSearch)
    expect(within(reopenedEditDialog).getByRole('listbox', { name: /active project members/i })).toBeInTheDocument()
    fireEvent.keyDown(assigneeSearch, { key: 'Escape' })
    expect(screen.getByRole('dialog', { name: /edit task/i })).toBeInTheDocument()
    expect(within(reopenedEditDialog).queryByRole('listbox', { name: /active project members/i })).not.toBeInTheDocument()
    const columnDropdown = within(reopenedEditDialog).getByLabelText(/column/i)
    expect(columnDropdown).toBeEnabled()
    fireEvent.click(columnDropdown)
    const doingOption = await within(reopenedEditDialog).findByRole('option', { name: /^doing$/i })
    fireEvent.keyDown(doingOption, { key: 'Escape' })
    expect(screen.getByRole('dialog', { name: /edit task/i })).toBeInTheDocument()
    expect(within(reopenedEditDialog).queryByRole('option', { name: /^doing$/i })).not.toBeInTheDocument()
    fireEvent.click(columnDropdown)
    fireEvent.click(await within(reopenedEditDialog).findByRole('option', { name: /^doing$/i }))
    expect(within(reopenedEditDialog).getByLabelText(/status/i)).toHaveTextContent(/current status/i)
    fireEvent.change(within(reopenedEditDialog).getByLabelText(/due date/i), { target: { value: '2026-06-01' } })
    fireEvent.click(within(reopenedEditDialog).getByRole('button', { name: /confirm task changes/i }))
    expect(within(reopenedEditDialog).getByText(/due date cannot be earlier than today/i)).toBeInTheDocument()

    fireEvent.change(within(reopenedEditDialog).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.change(within(reopenedEditDialog).getByLabelText(/due date/i), { target: { value: '2099-01-01' } })
    fireEvent.click(within(reopenedEditDialog).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task updated\.$/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one',
      expect.objectContaining({
        method: 'PUT',
        body: JSON.stringify({
          assigneeUserId: 'owner-user',
          description: 'Coordinate the complete launch plan across product and operations.',
          dueDate: '2099-01-01T00:00:00.000Z',
          statusId: 'status-review',
          title: 'Updated launch plan',
          version: 3,
        }),
      }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one/position',
      expect.objectContaining({
        method: 'PATCH',
        body: JSON.stringify({
          order: 1,
          targetColumnId: 'column-doing',
          version: 4,
        }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId preserves a task column that is missing from the local column list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        columnId: 'column-created-elsewhere',
        dueDate: '2099-01-01T09:30:00.000Z',
      }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        columnId: 'column-created-elsewhere',
        title: 'Updated launch plan',
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })

    expect(within(editDrawer).getByLabelText(/column/i)).toHaveTextContent(/current column/i)
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task updated\.$/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.some(([url, init]) => String(url).endsWith('/position') && init?.method === 'PATCH')).toBe(false)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one',
      expect.objectContaining({
        method: 'PUT',
        body: JSON.stringify({
          assigneeUserId: 'owner-user',
          description: 'Coordinate the complete launch plan across product and operations.',
          dueDate: '2099-01-01T09:30:00.000Z',
          statusId: 'status-open',
          title: 'Updated launch plan',
          version: 3,
        }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId refreshes the target column order before moving a task', async () => {
    const concurrentlyAddedTask = {
      id: 'task-two',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-doing',
      statusId: 'status-open',
      title: 'Newer target task',
      assigneeUserId: null,
      order: 1,
      dueDate: '2099-01-02T09:30:00.000Z',
    }
    const movedTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-doing',
      statusId: 'status-open',
      title: 'Draft launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2099-01-01T09:30:00.000Z',
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(boardTasksResponse([concurrentlyAddedTask]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([concurrentlyAddedTask, { ...movedTask, order: 2 }]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        columnId: 'column-doing',
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task updated\.$/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks/task-one/position',
      expect.objectContaining({
        method: 'PATCH',
        body: JSON.stringify({ order: 2, targetColumnId: 'column-doing', version: 3 }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId refreshes columns after a stale task move conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(/task was modified by another user/i)
    expect(fetcher.mock.calls.filter(([url]) => (
      String(url).endsWith('/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns')
    ))).toHaveLength(2)
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeEnabled())
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))
    await screen.findByRole('dialog', { name: 'Review task updates' })
    expect(fetcher.mock.calls.filter(([, init]) => init?.method === 'PATCH')).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId keeps failed post-update refresh recovery inside the task drawer', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh columns.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh columns.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(
      /task updated\. refresh columns to see the latest board state/i,
    )
    expect(within(editDrawer).getByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
    expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled()
    fireEvent.click(within(editDrawer).getByRole('button', { name: /refresh columns/i }))
    await waitFor(() => {
      expect(fetcher.mock.calls.filter(([url]) => (
        String(url).endsWith('/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns')
      ))).toHaveLength(3)
      expect(within(editDrawer).getByRole('button', { name: /refresh columns/i })).toBeEnabled()
    })
    expect(within(editDrawer).getByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
    expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled()
    vi.spyOn(window, 'confirm').mockReturnValueOnce(true)
    fireEvent.click(within(editDrawer).getByRole('button', { name: /cancel task changes/i }))
    expect(within(editDrawer).getByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
    expect(within(editDrawer).getByRole('button', { name: /edit task/i })).toBeDisabled()
    fireEvent.click(within(editDrawer).getByRole('button', { name: /close task details/i }))
    expect(screen.getByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId surfaces an inactive-board save failure inside the task drawer', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActive: false, isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Unsaved launch plan' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(/board is inactive/i)
    expect(within(editDrawer).queryByRole('button', { name: /edit task/i })).not.toBeInTheDocument()
    expect(within(editDrawer).getByLabelText(/task title/i)).toHaveValue('Unsaved launch plan')
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled())
  })

  it('/projects/:projectId/boards/:boardId keeps workspace recovery errors visible after a drawer refresh', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh columns.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActive: false, isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    // Settle the save before retrying the board refresh; the Task draft remains mounted.
    await act(async () => {
      fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))
    })

    expect(await within(editDrawer).findByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
    fireEvent.click(within(editDrawer).getByRole('button', { name: /refresh columns/i }))

    await waitFor(() => {
      expect(within(editDrawer).getAllByRole('alert').map(alert => alert.textContent).join(' ')).toMatch(/board is inactive/i)
    })
    expect(within(editDrawer).queryByRole('button', { name: /refresh columns/i })).not.toBeInTheDocument()
    expect(within(editDrawer).queryByRole('button', { name: /edit task/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId keeps failed workspace recovery visible after a drawer refresh', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh columns.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh board state.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    // Settle the save before retrying the board refresh; the Task draft remains mounted.
    await act(async () => {
      fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))
    })

    expect(await within(editDrawer).findByRole('button', { name: /refresh columns/i })).toBeInTheDocument()
    fireEvent.click(within(editDrawer).getByRole('button', { name: /refresh columns/i }))

    await waitFor(() => {
      expect(within(editDrawer).getAllByRole('alert').map(alert => alert.textContent).join(' ')).toMatch(/unable to refresh board state/i)
    })
    expect(within(editDrawer).queryByRole('button', { name: /refresh columns/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId surfaces workspace recovery when refresh fails after a drawer save', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActive: false, isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(
      /task updated, but the board state could not be refreshed\. board is inactive/i,
    )
    expect(within(editDrawer).getByLabelText(/task title/i)).toHaveValue('Updated launch plan')
    expect(within(editDrawer).queryByRole('button', { name: /edit task/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId does not overwrite a concurrent move after saving task details', async () => {
    const concurrentlyMovedTask = {
      columnId: 'column-doing',
      title: 'Updated launch plan',
      dueDate: '2099-01-01T09:30:00.000Z',
      version: 5,
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardTaskDetailsResponse(concurrentlyMovedTask))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardTaskDetailsResponse(concurrentlyMovedTask))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(/task was modified by another user after its details were saved/i)
    expect(fetcher.mock.calls.some(([, init]) => init?.method === 'PATCH')).toBe(false)
    expect(fetcher.mock.calls.filter(([url]) => (
      String(url).endsWith('/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns')
    ))).toHaveLength(2)
    expect(within(editDrawer).getByLabelText(/column/i)).toHaveTextContent(/^doing$/i)
  })

  it('/projects/:projectId/boards/:boardId refreshes the drawer when a combined edit only partially succeeds', async () => {
    const updatedTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-todo',
      statusId: 'status-open',
      title: 'Updated launch plan',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2099-01-01T09:30:00.000Z',
    }
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        title: 'Updated launch plan',
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task order was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Unable to refresh columns.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([updatedTask]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect((await within(editDrawer).findAllByRole('alert')).map(alert => alert.textContent).join(' ')).toMatch(
      /task details were saved, but the column could not be changed/i,
    )
    expect(within(editDrawer).getByLabelText(/task title/i)).toHaveValue('Updated launch plan')
    expect(within(editDrawer).getByLabelText(/column/i)).toHaveTextContent(/^doing$/i)
    expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled()
    fireEvent.click(within(editDrawer).getByRole('button', { name: /refresh columns/i }))
    await waitFor(() => {
      expect(within(editDrawer).getByText('This task changed while you were editing.')).toBeInTheDocument()
      expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled()
    })
  })

  it('/projects/:projectId/boards/:boardId recovers inactive workspace state after a partial task update', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardTaskDetailsResponse({
        title: 'Updated launch plan',
        dueDate: '2099-01-01T09:30:00.000Z',
        version: 4,
      }))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({
        isActiveMember: true,
        isProjectActive: false,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Updated launch plan' } })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await within(drawer).findByText(
      /task details were saved, but the column could not be changed\. project is inactive/i,
    )).toHaveAttribute('role', 'alert')
    expect(within(drawer).queryByRole('button', { name: /edit task/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^add task$/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId refreshes stale task details after an edit conflict', async () => {
    const concurrentlyMovedTask = {
      id: 'task-one',
      boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      columnId: 'column-doing',
      statusId: 'status-open',
      title: 'Launch plan updated elsewhere',
      assigneeUserId: 'owner-user',
      assigneeDisplayName: 'Ada Owner',
      assigneeUserName: 'ada-owner',
      order: 1,
      dueDate: '2099-01-01T09:30:00.000Z',
    }
    let taskWasChanged = false
    const fetcher = vi.fn<typeof fetch>(async (input, init) => {
      const url = String(input)
      if (url.includes('/auth/refresh')) {
        return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      }
      if (url.endsWith('/me')) return profileResponse()
      if (url.endsWith('/workspace-summary')) return boardWorkspaceSummaryResponse({ isActiveMember: true })
      if (url.endsWith('/columns')) return boardColumnsResponse()
      if (url.endsWith('/statuses')) return boardStatusesResponse()
      if (url.includes('/members?')) return activeProjectMembersResponse()
      if (url.endsWith('/tasks/task-one')) {
        if (init?.method === 'PUT') {
          taskWasChanged = true
          return jsonResponse({ error: 'Task was modified by another user.' }, { status: 409, statusText: 'Conflict' })
        }
        return boardTaskDetailsResponse(taskWasChanged ? {
          columnId: 'column-doing',
          title: 'Launch plan updated elsewhere',
          dueDate: '2099-01-01T09:30:00.000Z',
          version: 4,
        } : { dueDate: '2099-01-01T09:30:00.000Z' })
      }
      if (url.includes('/tasks?columnId=column-todo')) return taskWasChanged ? boardTasksResponse([]) : boardTasksResponse()
      if (url.includes('/tasks?columnId=column-doing')) return boardTasksResponse(taskWasChanged ? [concurrentlyMovedTask] : [])
      return jsonResponse({ error: `Unhandled request: ${url}` }, { status: 500 })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'My stale update' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    await within(editDrawer).findByText('This task changed while you were editing.')
    expect(within(editDrawer).getByLabelText(/task title/i)).toHaveValue('My stale update')
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeEnabled())
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))
    const comparison = await screen.findByRole('dialog', { name: 'Review task updates' })
    expect(within(comparison).getByRole('button', { name: 'Apply reviewed updates' })).toBeDisabled()
    fireEvent.click(within(comparison).getByLabelText('Keep my title'))
    fireEvent.click(within(comparison).getByRole('button', { name: 'Apply reviewed updates' }))
    expect(within(editDrawer).getByLabelText(/task title/i)).toHaveValue('My stale update')
    expect(within(editDrawer).getByLabelText(/column/i)).toHaveTextContent(/^doing$/i)
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeEnabled())
    expect(fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId preserves a stale draft when the task was deleted elsewhere', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Update deleted task' } })
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task not found\.$/i)).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /edit task/i })).toBeInTheDocument()
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled())
    expect(screen.queryByRole('article', { name: /draft launch plan/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId preserves the intended draft when deletion follows a partial save', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' }))
      .mockResolvedValueOnce(activeProjectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Task not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByText(/no tasks in this column yet/i)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    const drawer = await screen.findByRole('dialog', { name: /draft launch plan/i })
    fireEvent.click(within(drawer).getByRole('button', { name: /edit task/i }))
    const editDrawer = await screen.findByRole('dialog', { name: /edit task/i })
    fireEvent.change(within(editDrawer).getByLabelText(/task title/i), { target: { value: 'Saved before deletion' } })
    fireEvent.click(within(editDrawer).getByLabelText(/column/i))
    fireEvent.click(await within(editDrawer).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(editDrawer).getByRole('button', { name: /confirm task changes/i }))

    expect(await screen.findByText(/^task not found\.$/i)).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /edit task/i })).toBeInTheDocument()
    await waitFor(() => expect(within(editDrawer).getByRole('button', { name: /confirm task changes/i })).toBeDisabled())
    expect(screen.queryByText(/task details were saved, but the column could not be changed/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('article', { name: /draft launch plan/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId opens the create task modal for authorized users', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('region', { name: /board columns/i })
    fireEvent.click(screen.getByRole('button', { name: /^add task$/i }))

    const dialog = screen.getByRole('dialog', { name: /create task/i })
    expect(within(dialog).getByLabelText(/task title/i)).toBeInTheDocument()
    expect(within(dialog).getByLabelText(/column/i)).toHaveTextContent(/todo/i)
    expect(within(dialog).getByLabelText(/status/i)).toHaveTextContent(/open/i)
    expect(within(dialog).getByLabelText(/due date/i)).toBeInTheDocument()
    expect(within(dialog).getByRole('combobox', { name: /assignee/i })).toHaveAttribute('placeholder', 'Search active members')
    const columnDropdown = within(dialog).getByLabelText(/column/i)
    fireEvent.keyDown(columnDropdown, { key: 'ArrowDown' })
    const todoOption = await within(dialog).findByRole('option', { name: /^todo$/i })
    fireEvent.keyDown(todoOption, { key: 'ArrowDown' })
    fireEvent.keyDown(await within(dialog).findByRole('option', { name: /^doing$/i }), { key: 'Enter' })
    expect(columnDropdown).toHaveTextContent(/doing/i)
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=8&status=active',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/projects/:projectId/boards/:boardId preselects the column when creating a task from a lane', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const doingColumn = within(board).getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(doingColumn).not.toBeNull()
    fireEvent.click(within(doingColumn as HTMLElement).getByRole('button', { name: /add task to doing/i }))

    const dialog = screen.getByRole('dialog', { name: /create task/i })
    expect(within(dialog).getByLabelText(/column/i)).toHaveTextContent(/doing/i)
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=8&status=active',
        expect.objectContaining({ method: 'GET' }),
      )
    })
  })

  it('/projects/:projectId/boards/:boardId creates a task and refreshes the task list', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date(2026, 6, 10, 9))

    let didCreateTask = false
    const fetcher = vi.fn<typeof fetch>(async (input, init) => {
      const url = String(input)
      const method = init?.method ?? 'GET'

      if (url.includes('/auth/refresh')) {
        return jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }

      if (url.endsWith('/me')) {
        return profileResponse()
      }

      if (url.includes('/workspace-summary')) {
        return boardWorkspaceSummaryResponse({ isOwner: true })
      }

      if (url.endsWith('/columns')) {
        return boardColumnsResponse()
      }

      if (url.endsWith('/statuses')) {
        return boardStatusesResponse()
      }

      if (url.includes('/members?')) {
        return activeProjectMembersResponse()
      }

      if (url.endsWith('/tasks') && method === 'POST') {
        didCreateTask = true
        return jsonResponse({
          id: 'task-created',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          columnId: 'column-doing',
          statusId: 'status-progress',
          title: 'Write release notes',
          description: 'Capture board task creation behavior.',
          assigneeUserId: 'grace-user',
          assigneeDisplayName: 'Grace Hopper',
          assigneeUserName: 'grace',
          order: 1,
          dueDate: '2026-07-12T00:00:00.000Z',
          createdAt: '2026-07-08T00:00:00Z',
          updatedAt: '2026-07-08T00:00:00Z',
          version: 1,
        })
      }

      if (url.includes('/tasks?columnId=column-todo')) {
        return boardTasksResponse([])
      }

      if (url.includes('/tasks?columnId=column-doing')) {
        return boardTasksResponse(didCreateTask
          ? [
              {
                id: 'task-created',
                boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
                columnId: 'column-doing',
                statusId: 'status-progress',
                title: 'Write release notes',
                assigneeUserId: 'grace-user',
                assigneeDisplayName: 'Grace Hopper',
                assigneeUserName: 'grace',
                order: 1,
                dueDate: '2026-07-12T00:00:00.000Z',
              },
            ]
          : [])
      }

      return jsonResponse({ error: `Unhandled request: ${url}` }, { status: 500, statusText: 'Internal Server Error' })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('region', { name: /board columns/i })
    fireEvent.click(screen.getByRole('button', { name: /^add task$/i }))
    const dialog = screen.getByRole('dialog', { name: /create task/i })
    expect(within(dialog).getByLabelText(/due date/i)).toHaveAttribute('min', '2026-07-10')
    fireEvent.click(within(dialog).getByLabelText(/column/i))
    fireEvent.click(await within(dialog).findByRole('option', { name: /^doing$/i }))
    fireEvent.click(within(dialog).getByLabelText(/status/i))
    fireEvent.click(await within(dialog).findByRole('option', { name: /^in progress$/i }))
    fireEvent.change(within(dialog).getByLabelText(/task title/i), {
      target: { value: 'Write release notes' },
    })
    fireEvent.change(within(dialog).getByLabelText(/description/i), {
      target: { value: 'Capture board task creation behavior.' },
    })
    fireEvent.change(within(dialog).getByLabelText(/due date/i), {
      target: { value: '2026-07-12' },
    })
    const assigneeSearch = within(dialog).getByRole('combobox', { name: /assignee/i })
    fireEvent.focus(assigneeSearch)
    fireEvent.change(assigneeSearch, { target: { value: 'Grace' } })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=8&status=active&search=Grace',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.click(await within(dialog).findByRole('option', { name: /grace hopper/i }))
    fireEvent.click(within(dialog).getByRole('button', { name: /^create task$/i }))

    expect(await screen.findByText(/task created/i)).toBeInTheDocument()
    const refreshedDoingColumn = screen.getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(refreshedDoingColumn).not.toBeNull()
    const createdTaskCard = within(refreshedDoingColumn as HTMLElement).getByRole('article', { name: /write release notes/i })
    expect(createdTaskCard).toHaveTextContent(/in progress/i)
    expect(createdTaskCard).toHaveTextContent(/grace hopper/i)
    expect(createdTaskCard).not.toHaveTextContent(/grace-user/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks',
      expect.objectContaining({
        method: 'POST',
        body: JSON.stringify({
          assigneeUserId: 'grace-user',
          columnId: 'column-doing',
          description: 'Capture board task creation behavior.',
          dueDate: '2026-07-12T00:00:00.000Z',
          order: 1,
          statusId: 'status-progress',
          title: 'Write release notes',
        }),
      }),
    )
  })

  it('/projects/:projectId/boards/:boardId displays create task validation errors clearly', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date(2026, 6, 10, 9))

    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(activeProjectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('region', { name: /board columns/i })
    fireEvent.click(screen.getByRole('button', { name: /^add task$/i }))
    const dialog = screen.getByRole('dialog', { name: /create task/i })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=8&status=active',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create task$/i }))

    expect(within(dialog).getByText(/task title is required/i)).toBeInTheDocument()
    expect(within(dialog).getByText(/due date is required/i)).toBeInTheDocument()
    expect(within(dialog).getByLabelText(/task title/i)).toHaveAccessibleDescription(/task title is required/i)
    expect(within(dialog).getByLabelText(/due date/i)).toHaveAccessibleDescription(/due date is required/i)
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks',
      expect.anything(),
    )

    fireEvent.change(within(dialog).getByLabelText(/task title/i), {
      target: { value: 'Write release notes' },
    })
    fireEvent.click(within(dialog).getByLabelText(/column/i))
    fireEvent.click(await within(dialog).findByRole('option', { name: /^todo$/i }))
    fireEvent.click(within(dialog).getByLabelText(/status/i))
    fireEvent.click(await within(dialog).findByRole('option', { name: /^open$/i }))
    fireEvent.change(within(dialog).getByLabelText(/due date/i), {
      target: { value: '2026-07-09' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create task$/i }))

    expect(within(dialog).getByText(/due date cannot be earlier than today/i)).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/tasks',
      expect.anything(),
    )
  })

  it('/projects/:projectId/boards/:boardId refreshes stale task status options after create validation fails', async () => {
    let shouldReturnRefreshedStatuses = false
    const fetcher = vi.fn<typeof fetch>(async (input, init) => {
      const url = String(input)
      const method = init?.method ?? 'GET'

      if (url.includes('/auth/refresh')) {
        return jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        })
      }

      if (url.endsWith('/me')) {
        return profileResponse()
      }

      if (url.includes('/workspace-summary')) {
        return boardWorkspaceSummaryResponse({ isOwner: true })
      }

      if (url.endsWith('/columns')) {
        return boardColumnsResponse()
      }

      if (url.endsWith('/statuses')) {
        return shouldReturnRefreshedStatuses
          ? boardStatusesResponse([
              {
                id: 'status-review',
                boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
                name: 'Review',
                version: 1,
              },
            ])
          : boardStatusesResponse()
      }

      if (url.includes('/tasks?columnId=')) {
        return boardTasksResponse([])
      }

      if (url.includes('/members?')) {
        return activeProjectMembersResponse()
      }

      if (url.endsWith('/tasks') && method === 'POST') {
        shouldReturnRefreshedStatuses = true
        return jsonResponse(
          { error: 'Status not found.' },
          { status: 404, statusText: 'Not Found' },
        )
      }

      return jsonResponse({ error: `Unhandled request: ${url}` }, { status: 500, statusText: 'Internal Server Error' })
    })
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('region', { name: /board columns/i })
    fireEvent.click(screen.getByRole('button', { name: /^add task$/i }))
    const dialog = screen.getByRole('dialog', { name: /create task/i })
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=8&status=active',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.change(within(dialog).getByLabelText(/task title/i), {
      target: { value: 'Write release notes' },
    })
    fireEvent.change(within(dialog).getByLabelText(/due date/i), {
      target: { value: '2099-01-01' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create task$/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/status not found/i)
    await waitFor(() => {
      expect(within(dialog).getByLabelText(/status/i)).toHaveTextContent(/review/i)
    })
  })

  it('/projects/:projectId/boards/:boardId does not edge-scroll columns on hover without dragging', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    Object.defineProperty(board, 'scrollWidth', { configurable: true, value: 1800 })
    Object.defineProperty(board, 'clientWidth', { configurable: true, value: 1000 })
    Object.defineProperty(board, 'getBoundingClientRect', {
      configurable: true,
      value: () => ({
        bottom: 400,
        height: 300,
        left: 0,
        right: 1000,
        top: 100,
        width: 1000,
        x: 0,
        y: 100,
        toJSON: () => undefined,
      }),
    })
    board.scrollLeft = 200

    fireEvent.pointerMove(board, { clientX: 5 })

    expect(board.closest('.board-column-scroll-frame')).not.toHaveClass('is-scrolling-left')
    expect(board.scrollLeft).toBe(200)
  })

  it('/projects/:projectId/boards/:boardId edge-scrolls columns from dragover during a drag', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    vi.useFakeTimers()
    Object.defineProperty(board, 'scrollWidth', { configurable: true, value: 1800 })
    Object.defineProperty(board, 'clientWidth', { configurable: true, value: 1000 })
    Object.defineProperty(board, 'getBoundingClientRect', {
      configurable: true,
      value: () => ({
        bottom: 400,
        height: 300,
        left: 0,
        right: 1000,
        top: 100,
        width: 1000,
        x: 0,
        y: 100,
        toJSON: () => undefined,
      }),
    })
    board.scrollLeft = 200
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    const doingColumn = within(board).getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    expect(doingColumn).not.toBeNull()
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'column-todo'),
      setData: vi.fn(),
    }

    fireEvent.dragStart(todoColumn as HTMLElement, { dataTransfer })
    expect(dataTransfer.setData).toHaveBeenCalledWith('text/plain', 'column-todo')
    await act(async () => undefined)
    const dragOverEvent = createEvent.dragOver(doingColumn as HTMLElement, { dataTransfer })
    Object.defineProperty(dragOverEvent, 'clientX', { value: 995 })
    fireEvent(doingColumn as HTMLElement, dragOverEvent)
    expect(dataTransfer.dropEffect).toBe('move')

    expect(vi.getTimerCount()).toBeGreaterThan(0)

    fireEvent.dragEnd(todoColumn as HTMLElement)
    expect(vi.getTimerCount()).toBe(0)
  })

  it('/projects/:projectId/boards/:boardId shows an empty board workspace when no columns exist', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse())
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /no columns yet/i })).toBeInTheDocument()
    expect(screen.getByText(/task lanes/i)).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: /board layout preview/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId lets owners manage statuses in a modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse({
        id: 'status-review',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Review',
        version: 1,
      }))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 1,
          isActive: false,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: false,
        },
        {
          id: 'status-review',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Review',
          version: 1,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 1,
          isActive: false,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
          isActive: false,
        },
        {
          id: 'status-review',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready for Review',
          version: 2,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 1,
          isActive: false,
        },
        {
          id: 'status-review',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready for Review',
          version: 2,
          isActive: false,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    let dialog = screen.getByRole('dialog', { name: /board statuses/i })
    expect(within(dialog).queryByRole('heading', { name: /add status/i })).not.toBeInTheDocument()
    expect(within(dialog).getByRole('heading', { name: /status list/i })).toBeInTheDocument()
    expect(within(dialog).getByText(/^open$/i)).toBeInTheDocument()
    expect(within(dialog).getByText(/^in progress$/i)).toBeInTheDocument()
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    expect(within(dialog).getByRole('heading', { name: /add status/i })).toBeInTheDocument()
    vi.useFakeTimers()
    fireEvent.click(within(dialog).getByRole('button', { name: /^cancel$/i }))
    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    act(() => {
      vi.advanceTimersByTime(500)
    })
    expect(within(dialog).getByLabelText(/status name/i)).toBeInTheDocument()
    vi.useRealTimers()

    vi.useFakeTimers()
    fireEvent.click(within(dialog).getByRole('button', { name: /^cancel$/i }))
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    act(() => {
      vi.advanceTimersByTime(500)
    })
    expect(within(dialog).getByRole('heading', { name: /edit status/i })).toBeInTheDocument()
    expect(within(dialog).getByLabelText(/status name/i)).toHaveValue('Open')
    fireEvent.click(within(dialog).getByRole('button', { name: /cancel edit/i }))
    vi.useRealTimers()

    vi.useFakeTimers()
    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    fireEvent.click(within(dialog).getByRole('button', { name: /^cancel$/i }))
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    act(() => {
      vi.advanceTimersByTime(500)
    })
    expect(within(openItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })).toBeInTheDocument()
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^cancel$/i }))
    vi.useRealTimers()

    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    const statusNameInput = within(dialog).getByLabelText(/status name/i)
    const statusList = within(dialog).getByRole('list', { name: /task statuses/i })
    expect(Boolean(statusNameInput.compareDocumentPosition(statusList) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true)
    fireEvent.change(statusNameInput, {
      target: { value: 'Review' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /create status/i }))
    expect(await within(dialog).findByText(/status created/i)).toBeInTheDocument()
    expect(within(dialog).getByText(/^review$/i)).toBeInTheDocument()
    await waitFor(() => expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument())

    const reviewItem = within(dialog).getByText(/^review$/i).closest('article')
    expect(reviewItem).not.toBeNull()
    fireEvent.click(within(reviewItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    expect(within(dialog).getByRole('heading', { name: /edit status/i })).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /cancel edit/i }))
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()
    fireEvent.click(within(reviewItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    expect(within(dialog).getByRole('heading', { name: /edit status/i })).toBeInTheDocument()
    fireEvent.click(within(reviewItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    const editDeleteConfirmation = within(reviewItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })
    expect(reviewItem).toHaveClass('is-pending-delete')
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()
    fireEvent.click(within(editDeleteConfirmation).getByRole('button', { name: /^cancel$/i }))
    expect(within(dialog).queryByRole('alertdialog', { name: /are you sure/i })).not.toBeInTheDocument()
    fireEvent.click(within(reviewItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    expect(within(dialog).getByRole('heading', { name: /edit status/i })).toBeInTheDocument()
    fireEvent.change(within(dialog).getByLabelText(/status name/i), {
      target: { value: 'Ready for Review' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /update status/i }))
    expect(await screen.findByText(/status updated/i)).toBeInTheDocument()
    dialog = screen.getByRole('dialog', { name: /board statuses/i })
    expect(within(dialog).getByText(/^ready for review$/i)).toBeInTheDocument()
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()

    const progressItem = within(dialog).getByText(/^in progress$/i).closest('article')
    expect(progressItem).not.toBeNull()
    fireEvent.click(within(progressItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    const confirmation = within(progressItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })
    expect(progressItem).toHaveClass('is-pending-delete')
    fireEvent.click(within(confirmation).getByRole('button', { name: /delete status/i }))

    expect(await within(dialog).findByText(/status deleted/i)).toBeInTheDocument()
    expect(within(dialog).queryByText(/^in progress$/i)).not.toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('button', { name: /close status management/i }))
    expect(screen.queryByRole('dialog', { name: /board statuses/i })).not.toBeInTheDocument()
    expect(screen.getByRole('region', { name: /board columns/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/statuses',
      expect.objectContaining({ method: 'POST', body: JSON.stringify({ name: 'Review', outcome: 'None' }) }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/statuses/status-review',
      expect.objectContaining({ method: 'PUT', body: JSON.stringify({ name: 'Ready for Review', version: 1, outcome: 'None' }) }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/statuses/status-progress?version=1',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/projects/:projectId/boards/:boardId opens create status when the last status is deleted', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-only',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Only Status',
          version: 1,
        },
      ], false))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardStatusesResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()

    const onlyItem = within(dialog).getByText(/^only status$/i).closest('article')
    expect(onlyItem).not.toBeNull()
    fireEvent.click(within(onlyItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    const confirmation = within(onlyItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /delete status/i }))

    expect(await within(dialog).findByText(/status deleted/i)).toBeInTheDocument()
    expect(within(dialog).getByText(/no statuses configured/i)).toBeInTheDocument()
    expect(within(dialog).getByRole('heading', { name: /add status/i })).toBeInTheDocument()
    expect(within(dialog).getByLabelText(/status name/i)).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId locks status recovery when delete succeeds but refresh fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-only',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Only Status',
          version: 1,
        },
      ], false))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Statuses could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const onlyItem = within(dialog).getByText(/^only status$/i).closest('article')
    expect(onlyItem).not.toBeNull()
    fireEvent.click(within(onlyItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    fireEvent.click(within(onlyItem as HTMLElement).getByRole('button', { name: /delete status/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      /status deleted\. refresh statuses to see the latest board state/i,
    )
    expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeDisabled()

    fireEvent.click(within(dialog).getByRole('button', { name: /^refresh statuses$/i }))

    expect(await within(dialog).findByText(/no statuses configured/i)).toBeInTheDocument()
    await waitFor(() => expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeEnabled())
  })

  it('/projects/:projectId/boards/:boardId shows duplicate status name validation inside the modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    fireEvent.change(within(dialog).getByLabelText(/status name/i), {
      target: { value: ' open ' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /create status/i }))

    expect(within(dialog).getByText(/status name already exists/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url, options]) =>
      String(url).endsWith('/statuses') && options?.method === 'POST',
    )).toHaveLength(0)
  })

  it('/projects/:projectId/boards/:boardId keeps status delete failures inline on the selected status', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Status contains tasks.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const progressItem = within(dialog).getByText(/^in progress$/i).closest('article')
    expect(progressItem).not.toBeNull()

    fireEvent.click(within(progressItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    const confirmation = within(progressItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /delete status/i }))

    expect(await within(confirmation).findByRole('alert')).toHaveTextContent(/status contains tasks/i)
    expect(progressItem).toHaveClass('is-pending-delete')
    expect(within(progressItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })).toBeInTheDocument()
    expect(within(dialog).getAllByText(/^in progress$/i).length).toBeGreaterThan(0)
  })

  it('/projects/:projectId/boards/:boardId surfaces a status create refresh failure without showing stale save failure', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse({
        id: 'status-review',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Review',
        version: 1,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Statuses could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Open',
          version: 1,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
        },
        {
          id: 'status-review',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Review',
          version: 1,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    fireEvent.click(within(dialog).getByRole('button', { name: /add status/i }))
    fireEvent.change(within(dialog).getByLabelText(/status name/i), {
      target: { value: 'Review' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /create status/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/status created/i)
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/refresh statuses/i)
    expect(within(dialog).queryByText(/unable to create status/i)).not.toBeInTheDocument()
    await waitFor(() => expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument())
    expect(within(dialog).queryByText(/^review$/i)).not.toBeInTheDocument()

    expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeDisabled()

    fireEvent.click(within(dialog).getByRole('button', { name: /^refresh statuses$/i }))

    expect(await within(dialog).findByText(/^review$/i)).toBeInTheDocument()
    await waitFor(() => expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument())
    expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeEnabled()
  })

  it('/projects/:projectId/boards/:boardId surfaces a status edit refresh failure without showing stale save failure', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Statuses could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse([
        {
          id: 'status-open',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          version: 2,
        },
        {
          id: 'status-progress',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'In Progress',
          version: 1,
        },
      ]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    expect(await screen.findByRole('heading', { name: /delivery board/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))

    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^edit$/i }))
    fireEvent.change(within(dialog).getByLabelText(/status name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /update status/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/status updated/i)
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/refresh statuses/i)
    expect(within(dialog).queryByText(/unable to update status/i)).not.toBeInTheDocument()
    expect(within(dialog).queryByLabelText(/status name/i)).not.toBeInTheDocument()
    expect(within(dialog).getByText(/^open$/i)).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: /close status management/i })).toBeDisabled()

    fireEvent.click(within(dialog).getByRole('button', { name: /^refresh statuses$/i }))

    expect(await within(dialog).findByText(/^ready$/i)).toBeInTheDocument()
    expect(within(dialog).queryByText(/^open$/i)).not.toBeInTheDocument()
    await waitFor(() => expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument())
  })

  it('/projects/:projectId/boards/:boardId lets owners create a column and refreshes columns only', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: 'column-ready',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Ready',
        order: 1,
        version: 1,
      }))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-ready',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          order: 1,
          version: 1,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click((await screen.findAllByRole('button', { name: /add column/i }))[0])
    const dialog = screen.getByRole('dialog', { name: /create column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create$/i }))

    expect(await screen.findByText(/column created/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^ready$/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns',
      expect.objectContaining({
        method: 'POST',
        body: JSON.stringify({ name: 'Ready' }),
      }),
    )
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(1)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId surfaces a create refresh failure without showing stale success', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: 'column-ready',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Ready',
        order: 1,
        version: 1,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-ready',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          order: 1,
          version: 1,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click((await screen.findAllByRole('button', { name: /add column/i }))[0])
    const dialog = screen.getByRole('dialog', { name: /create column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/column created/i)
    expect(screen.getByRole('alert')).toHaveTextContent(/refresh columns/i)
    expect(screen.queryByText(/^column created\.$/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^ready$/i })).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /^refresh columns$/i }))

    expect(await screen.findByRole('heading', { name: /^ready$/i })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId refreshes workspace state when the column refresh retry hits a lifecycle conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: 'column-ready',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Ready',
        order: 1,
        version: 1,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true, isProjectActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click((await screen.findAllByRole('button', { name: /add column/i }))[0])
    const dialog = screen.getByRole('dialog', { name: /create column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/refresh columns/i)

    fireEvent.click(screen.getByRole('button', { name: /^refresh columns$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/project is inactive/i)
    expect(screen.queryByText(/refresh columns/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId refreshes workspace state after a create refresh lifecycle conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: 'column-ready',
        boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        name: 'Ready',
        order: 1,
        version: 1,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true, isProjectActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click((await screen.findAllByRole('button', { name: /add column/i }))[0])
    const dialog = screen.getByRole('dialog', { name: /create column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/project is inactive/i)
    expect(screen.queryByRole('dialog', { name: /create column/i })).not.toBeInTheDocument()
    expect(screen.queryByText(/refresh columns/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId shows column validation errors when creation fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse([]))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Column name already exists.' },
        { status: 409, statusText: 'Conflict' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    fireEvent.click((await screen.findAllByRole('button', { name: /add column/i }))[0])
    const dialog = screen.getByRole('dialog', { name: /create column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Todo' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create$/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/column name already exists/i)
    expect(screen.getByRole('dialog', { name: /create column/i })).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId lets owners edit, reorder, and delete empty columns', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 2,
          version: 1,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 1,
          version: 2,
          isActive: false,
        },
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          order: 2,
          version: 3,
          isActive: false,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Ready',
          order: 1,
          version: 4,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^edit$/i }))
    const dialog = screen.getByRole('dialog', { name: /edit column/i })
    fireEvent.change(within(dialog).getByLabelText(/column name/i), {
      target: { value: 'Ready' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^update$/i }))

    expect(await screen.findByText(/column updated/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^ready$/i })).toBeInTheDocument()

    const readyColumn = screen.getByRole('heading', { name: /^ready$/i }).closest('section')
    expect(readyColumn).not.toBeNull()
    expect(within(readyColumn as HTMLElement).queryByRole('button', { name: /move right/i })).not.toBeInTheDocument()
    const doingColumnBeforeReorder = screen.getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(doingColumnBeforeReorder).not.toBeNull()
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'column-todo'),
      setData: vi.fn(),
    }
    fireEvent.dragStart(readyColumn as HTMLElement, { dataTransfer })
    fireEvent.dragOver(doingColumnBeforeReorder as HTMLElement, { dataTransfer })
    fireEvent.drop(doingColumnBeforeReorder as HTMLElement, { dataTransfer })

    expect(await screen.findByText(/column order updated/i)).toBeInTheDocument()

    const doingColumn = screen.getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(doingColumn).not.toBeNull()
    fireEvent.click(within(doingColumn as HTMLElement).getByRole('button', { name: /more actions for doing/i }))
    fireEvent.click(within(doingColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByText(/column deleted/i)).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^doing$/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns/column-todo',
      expect.objectContaining({
        method: 'PUT',
        body: JSON.stringify({ name: 'Ready', version: 1 }),
      }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns/column-todo/order',
      expect.objectContaining({
        method: 'PATCH',
        body: JSON.stringify({ order: 2, version: 2 }),
      }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/columns/column-doing?version=2',
      expect.objectContaining({ method: 'DELETE' }),
    )
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(1)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId surfaces a delete refresh failure without hidden modal errors', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 1,
          version: 1,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const doingColumn = within(board).getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(doingColumn).not.toBeNull()
    fireEvent.click(within(doingColumn as HTMLElement).getByRole('button', { name: /more actions for doing/i }))
    fireEvent.click(within(doingColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/column deleted/i)
    expect(screen.getByRole('alert')).toHaveTextContent(/refresh columns/i)
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
    expect(screen.queryByText(/^column deleted\.$/i)).not.toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^doing$/i })).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /^refresh columns$/i }))

    expect(await waitFor(() => screen.queryByRole('heading', { name: /^doing$/i }))).not.toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId surfaces a reorder refresh failure without stale success', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Columns could not be loaded.' },
        { status: 500, statusText: 'Internal Server Error' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse([
        {
          id: 'column-doing',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Doing',
          order: 1,
          version: 2,
        },
        {
          id: 'column-todo',
          boardId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          name: 'Todo',
          order: 2,
          version: 2,
        },
      ]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    const doingColumn = within(board).getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    expect(doingColumn).not.toBeNull()
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'column-todo'),
      setData: vi.fn(),
    }
    fireEvent.dragStart(todoColumn as HTMLElement, { dataTransfer })
    fireEvent.dragOver(doingColumn as HTMLElement, { dataTransfer })
    fireEvent.drop(doingColumn as HTMLElement, { dataTransfer })

    expect(await screen.findByRole('alert')).toHaveTextContent(/column order updated/i)
    expect(screen.getByRole('alert')).toHaveTextContent(/refresh columns/i)
    expect(screen.queryByText(/^column order updated\.$/i)).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /^refresh columns$/i }))

    await waitFor(() => {
      const headings = within(screen.getByRole('region', { name: /board columns/i }))
        .getAllByRole('heading')
        .filter(heading => heading.textContent === 'Doing' || heading.textContent === 'Todo')
        .map(heading => heading.textContent)

      expect(headings).toEqual(['Doing', 'Todo'])
    })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId refreshes workspace state after a reorder refresh lifecycle conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true, isProjectActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    const doingColumn = within(board).getByRole('heading', { name: /^doing$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    expect(doingColumn).not.toBeNull()
    const dataTransfer = {
      dropEffect: '',
      effectAllowed: '',
      getData: vi.fn(() => 'column-todo'),
      setData: vi.fn(),
    }
    fireEvent.dragStart(todoColumn as HTMLElement, { dataTransfer })
    fireEvent.dragOver(doingColumn as HTMLElement, { dataTransfer })
    fireEvent.drop(doingColumn as HTMLElement, { dataTransfer })

    expect(await screen.findByRole('alert')).toHaveTextContent(/project is inactive/i)
    expect(screen.queryByText(/refresh columns/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/^column order updated\.$/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: /board columns/i })).queryByRole('button', { name: /^delete$/i }))
      .not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId blocks deleting columns that contain tasks', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/column contains tasks/i)
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId shows server delete validation inside the confirmation modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Column contains tasks.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await within(confirmation).findByRole('alert')).toHaveTextContent(/column contains tasks/i)
    expect(screen.getByRole('alertdialog', { name: /delete column/i })).toBeInTheDocument()
    expect(screen.queryByText(/column deleted/i)).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId refreshes a column reactivated after delete confirmation opens', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Column must be inactive before it can be permanently deleted.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const todoColumn = (await screen.findByRole('heading', { name: /^todo$/i })).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/column must be inactive/i)
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
    const refreshedTodoColumn = screen.getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(refreshedTodoColumn).not.toBeNull()
    expect(within(refreshedTodoColumn as HTMLElement).getByText(/^active$/i)).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId refreshes a status reactivated after delete confirmation opens', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse(undefined, false))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Status must be inactive before it can be permanently deleted.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardStatusesResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    await screen.findByRole('heading', { name: /delivery board/i })
    fireEvent.click(screen.getByRole('button', { name: /manage statuses/i }))
    const dialog = screen.getByRole('dialog', { name: /board statuses/i })
    const openItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(openItem).not.toBeNull()
    fireEvent.click(within(openItem as HTMLElement).getByRole('button', { name: /^delete$/i }))
    const confirmation = within(openItem as HTMLElement).getByRole('alertdialog', { name: /are you sure/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /delete status/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/status must be inactive/i)
    expect(within(dialog).queryByRole('alertdialog', { name: /are you sure/i })).not.toBeInTheDocument()
    const refreshedOpenItem = within(dialog).getByText(/^open$/i).closest('article')
    expect(refreshedOpenItem).not.toBeNull()
    expect(within(refreshedOpenItem as HTMLElement).getByText(/^active$/i)).toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId refreshes workspace state after an inactive board column delete conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/board is inactive/i)
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
    expect(screen.getAllByText(/^inactive$/i).length).toBeGreaterThan(0)
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: /board columns/i })).queryByRole('button', { name: /^delete$/i }))
      .not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
  })

  it('/projects/:projectId/boards/:boardId shows a read-only workspace when an owner refreshes an inactive project conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true, isProjectActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/project is inactive/i)
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
    expect(screen.getByRole('region', { name: /board columns/i })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^todo$/i })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: /board columns/i })).queryByRole('button', { name: /^delete$/i }))
      .not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId shows workspace unavailable when a member refreshes an inactive project conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isOwner: true }))
      .mockResolvedValueOnce(boardColumnsResponse(undefined, false))
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    const todoColumn = within(board).getByRole('heading', { name: /^todo$/i }).closest('section')
    expect(todoColumn).not.toBeNull()
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('button', { name: /more actions for todo/i }))
    fireEvent.click(within(todoColumn as HTMLElement).getByRole('menuitem', { name: /^delete$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /delete column/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^delete$/i }))

    expect(await screen.findByText(/board unavailable/i)).toBeInTheDocument()
    expect(screen.getByText(/project is inactive/i)).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog', { name: /delete column/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: /board columns/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/workspace-summary'))).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/statuses'))).toHaveLength(1)
  })

  it('/projects/:projectId/boards/:boardId hides column management for read-only boards', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: false, isOwner: false }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^add task$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /manage statuses/i })).not.toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /^edit$/i })).not.toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /^delete$/i })).not.toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /add task to/i })).not.toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /move left/i })).not.toBeInTheDocument()
  })

  it('/projects/:projectId/boards/:boardId hides owner actions for active members', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(boardWorkspaceSummaryResponse({ isActiveMember: true, isOwner: false }))
      .mockResolvedValueOnce(boardColumnsResponse())
      .mockResolvedValueOnce(boardStatusesResponse())
      .mockResolvedValueOnce(boardTasksResponse([]))
      .mockResolvedValueOnce(boardTasksResponse([]))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')

    const board = await screen.findByRole('region', { name: /board columns/i })
    expect(screen.queryByRole('button', { name: /add column/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /manage statuses/i })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /^add task$/i })).toBeInTheDocument()
    expect(within(board).getByRole('button', { name: /add task to todo/i })).toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /^edit$/i })).not.toBeInTheDocument()
    expect(within(board).queryByRole('button', { name: /^delete$/i })).not.toBeInTheDocument()
  })

  it('/projects/:id lets project owners create boards from a modal and refreshes the list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse({
        id: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
        projectId: '11111111-1111-1111-1111-111111111111',
        name: 'Release Board',
        description: 'Plan the release.',
        startDate: null,
        endDate: null,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
            name: 'Release Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 0,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()
    expect((await screen.findAllByText(/ada owner/i)).length).toBeGreaterThan(0)

    fireEvent.click(await screen.findByRole('button', { name: /^create board$/i }))
    const dialog = screen.getByRole('dialog', { name: /create board/i })

    expect(within(dialog).getByRole('button', { name: /^cancel$/i })).toHaveClass('cancel-button')

    fireEvent.change(within(dialog).getByLabelText(/board name/i), {
      target: { value: 'Release Board' },
    })
    fireEvent.change(within(dialog).getByLabelText(/board description/i), {
      target: { value: 'Plan the release.' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    expect(await screen.findByText(/board created/i)).toBeInTheDocument()
    expect(await screen.findByText(/release board/i)).toBeInTheDocument()

    const createCall = fetcher.mock.calls.find(([url, init]) =>
      String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards') &&
      init?.method === 'POST')
    expect(createCall).toBeTruthy()
    expect(JSON.parse(String(createCall?.[1]?.body))).toEqual({
      name: 'Release Board',
      description: 'Plan the release.',
      startDate: null,
      endDate: null,
    })
  })

  it('/projects/:id refreshes project state after an inactive project board create conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()

    fireEvent.click(await screen.findByRole('button', { name: /^create board$/i }))
    const dialog = screen.getByRole('dialog', { name: /create board/i })

    fireEvent.change(within(dialog).getByLabelText(/board name/i), {
      target: { value: 'Release Board' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /create board/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: /project status/i })).getByText(/^inactive$/i))
      .toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after a board create ownership 404', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()

    fireEvent.click(await screen.findByRole('button', { name: /^create board$/i }))
    const dialog = screen.getByRole('dialog', { name: /create board/i })

    fireEvent.change(within(dialog).getByLabelText(/board name/i), {
      target: { value: 'Release Board' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /create board/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    expect(await screen.findByRole('button', { name: /delivery board/i })).toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after an inactive project board details load conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false, isActive: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    })
    expect(screen.getByText(/^inactive$/i)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('list', { name: /project boards/i })).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after a board details access 404', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false, isActiveMember: false }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('list', { name: /project boards/i })).not.toBeInTheDocument()
  })

  it('/projects/:id validates board form required fields before submitting', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date(Date.UTC(2026, 6, 10, 9)))

    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()
    expect((await screen.findAllByText(/ada owner/i)).length).toBeGreaterThan(0)

    fireEvent.click(await screen.findByRole('button', { name: /^create board$/i }))
    const dialog = screen.getByRole('dialog', { name: /create board/i })
    expect(within(dialog).getByLabelText(/start date/i)).toHaveAttribute('min', '2026-06-10')
    expect(within(dialog).getByLabelText(/end date/i)).toHaveAttribute('min', '2026-06-10')

    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    expect(within(dialog).getByText(/board name is required/i)).toBeInTheDocument()

    fireEvent.change(within(dialog).getByLabelText(/board name/i), {
      target: { value: 'Launch board' },
    })
    fireEvent.change(within(dialog).getByLabelText(/start date/i), {
      target: { value: '2026-06-09' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    expect(within(dialog).getByText(/start date cannot be earlier than one month ago/i)).toBeInTheDocument()
    expect(fetcher.mock.calls.some(([url, init]) =>
      String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards') &&
      init?.method === 'POST')).toBe(false)
  })

  it('/projects/:id shows board API validation errors clearly in the modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(jsonResponse(
        {
          title: 'Validation failed',
          errors: {
            Name: ['Board name is already in use.'],
            EndDate: ['End date cannot be earlier than start date.'],
          },
        },
        { status: 400, statusText: 'Bad Request' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()
    expect((await screen.findAllByText(/ada owner/i)).length).toBeGreaterThan(0)

    fireEvent.click(await screen.findByRole('button', { name: /^create board$/i }))
    const dialog = screen.getByRole('dialog', { name: /create board/i })

    fireEvent.change(within(dialog).getByLabelText(/board name/i), {
      target: { value: 'Delivery Board' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: /^create board$/i }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(/board name is already in use/i)
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/end date cannot be earlier/i)
  })

  it('/projects/:id lets project owners edit boards in the drawer and refreshes the list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Updated Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    const boardEdit = within(boardActions).getByRole('button', { name: 'Edit board' })
    expect(within(boardActions).getByRole('link', { name: 'Open board' }).nextElementSibling).toHaveClass('project-side-action-separator')
    const boardHistory = within(boardActions).getByRole('button', { name: 'View board activity history' })
    expect(boardEdit).toBeVisible()
    expect(boardHistory).toBeVisible()
    expect(boardEdit.compareDocumentPosition(boardHistory) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    expect(within(drawer).queryByLabelText(/board name/i)).not.toBeInTheDocument()
    expect(within(drawer).queryByLabelText(/board description/i)).not.toBeInTheDocument()
    expect(within(drawer).getByText(/coordinate delivery tasks/i)).toBeInTheDocument()
    expect(within(drawer).getAllByText(/in progress/i).length).toBeGreaterThan(0)
    expect(within(drawer).getByText(/created at/i)).toBeInTheDocument()
    expect(within(drawer).getByText(/last updated/i)).toBeInTheDocument()

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))

    expect(within(drawer).getByLabelText(/board name/i)).not.toBeDisabled()
    expect(within(boardActions).getByRole('button', { name: /confirm board changes/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /cancel board changes/i })).toBeInTheDocument()

    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Draft Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /cancel board changes/i }))

    expect(within(drawer).queryByLabelText(/board name/i)).not.toBeInTheDocument()
    expect(within(drawer).getByRole('heading', { name: /delivery board/i })).toBeInTheDocument()

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(drawer).findByRole('status')).toHaveTextContent(/board updated/i)
    expect((await screen.findAllByText(/updated delivery board/i)).length).toBeGreaterThan(0)

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/drawer',
      expect.objectContaining({ method: 'GET' }),
    )

    const updateCall = fetcher.mock.calls.find(([url, init]) =>
      String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa') &&
      init?.method === 'PATCH')
    expect(updateCall).toBeTruthy()
    expect(JSON.parse(String(updateCall?.[1]?.body))).toEqual({
      name: 'Updated Delivery Board',
      description: 'Coordinate delivery tasks.',
      startDate: '2026-05-01T00:00:00.000Z',
      endDate: '2026-06-01T00:00:00.000Z',
      version: 7,
    })
  })

  it('/projects/:id keeps a successful board update distinct from a failed detail refresh', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board details refresh unavailable.' },
        { status: 503, statusText: 'Service Unavailable' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Updated Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Second Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 9,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Second Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(drawer).findByRole('status')).toHaveTextContent(/board updated/i)
    expect(within(drawer).getByRole('alert')).toHaveTextContent(
      /board updated, but board details could not be refreshed/i,
    )
    expect(within(drawer).queryByText(/unable to update board/i)).not.toBeInTheDocument()
    expect(within(drawer).queryByLabelText(/board name/i)).not.toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /edit board/i })).toBeDisabled()
    expect(within(boardActions).getByRole('button', { name: /deactivate board/i })).toBeDisabled()
    const boardList = screen.getByRole('list', { name: /project boards/i })
    expect(within(boardList).getByText(/updated delivery board/i)).toBeInTheDocument()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(boardActions).getByRole('button', { name: /edit board/i })).not.toBeDisabled()
    })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Second Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      const secondUpdateCall = fetcher.mock.calls.find(([url, init]) =>
        String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa') &&
        init?.method === 'PATCH' &&
        String(init.body).includes('Second Delivery Board'))

      expect(secondUpdateCall).toBeTruthy()
      expect(JSON.parse(String(secondUpdateCall?.[1]?.body))).toEqual({
        name: 'Second Delivery Board',
        description: 'Coordinate delivery tasks.',
        startDate: '2026-05-01T00:00:00.000Z',
        endDate: '2026-06-01T00:00:00.000Z',
        version: 8,
      })
    })
  })

  it('/projects/:id requires refreshing board details after a stale version update conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Updated Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 9,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      expect(within(drawer).getAllByRole('alert')[0]).toHaveTextContent(/board was modified by another user/i)
    })
    expect(within(drawer).getByRole('button', { name: /refresh board details/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(boardActions).getByRole('button', { name: /edit board/i })).not.toBeDisabled()
    })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      const secondUpdateCall = fetcher.mock.calls.find(([url, init]) =>
        String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa') &&
        init?.method === 'PATCH' &&
        String(init.body).includes('Updated Delivery Board') &&
        String(init.body).includes('"version":8'))

      expect(secondUpdateCall).toBeTruthy()
    })
  })

  it('/projects/:id requires refreshing board details after an inactive board update failure', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive' },
        { status: 400, statusText: 'Bad Request' },
      ))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
        status: 'InProgress',
        isActive: false,
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      expect(within(drawer).getAllByRole('alert')[0]).toHaveTextContent(/board is inactive/i)
    })
    expect(within(drawer).getByRole('button', { name: /refresh board details/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(drawer).getByText(/^inactive$/i)).toBeInTheDocument()
    })
    const inactiveBoardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    expect(within(inactiveBoardActions).getByRole('link', { name: /open board/i })).toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /edit board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).getByRole('button', { name: /reactivate board/i })).toBeInTheDocument()
    expect(within(drawer).queryByRole('button', { name: /refresh board details/i })).not.toBeInTheDocument()
    fireEvent.click(within(drawer).getByRole('button', { name: /close board details/i }))

    const boardList = screen.getByRole('list', { name: /project boards/i })
    expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(within(boardList).queryByText(/in progress/i)).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after an inactive project board update conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    })

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const refreshedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })

    const refreshedBoardActions = within(refreshedDrawer).getByRole('navigation', { name: /board actions/i })
    expect(within(refreshedBoardActions).getByRole('link', { name: /open board/i })).toBeInTheDocument()
    expect(within(refreshedBoardActions).queryByRole('button', { name: /edit board/i })).not.toBeInTheDocument()
    expect(within(refreshedBoardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /create board/i })).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after a board update ownership 404', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    expect(await screen.findByRole('button', { name: /delivery board/i })).toBeInTheDocument()
  })

  it('/projects/:id ignores stale board update refreshes after another board is opened', async () => {
    let resolveUpdate: (response: Response) => void = () => undefined
    const updatePromise = new Promise<Response>((resolve) => {
      resolveUpdate = resolve
    })
    let resolveSecondUpdate: (response: Response) => void = () => undefined
    const secondUpdatePromise = new Promise<Response>((resolve) => {
      resolveSecondUpdate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockReturnValueOnce(updatePromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        name: 'Retrospective Board',
        description: 'Review the sprint.',
        startDate: null,
        endDate: null,
        status: 'NotStarted',
        isActive: true,
        version: 3,
      }))
      .mockReturnValueOnce(secondUpdatePromise)
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
      .mockResolvedValueOnce(boardDetailsResponse({
        id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        name: 'Retrospective Board Updated',
        description: 'Review the sprint.',
        startDate: null,
        endDate: null,
        status: 'NotStarted',
        isActive: true,
        version: 4,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board Updated',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /retrospective board/i }))

    const secondDrawer = await screen.findByRole('dialog', { name: /retrospective board/i })
    expect(within(secondDrawer).getByText(/review the sprint/i)).toBeInTheDocument()

    const secondBoardActions = within(secondDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(secondBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(secondDrawer).getByLabelText(/board name/i), {
      target: { value: 'Retrospective Board Updated' },
    })
    fireEvent.click(within(secondBoardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(within(secondDrawer).getByLabelText(/board name/i)).toBeDisabled()
    expect(within(secondBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()

    await act(async () => {
      resolveUpdate(new Response(null, { status: 204 }))
      await updatePromise
    })

    await waitFor(() => {
      expect(screen.getByRole('dialog', { name: /retrospective board/i })).toBeInTheDocument()
    })
    expect(screen.queryByRole('dialog', { name: /updated delivery board/i })).not.toBeInTheDocument()
    expect(within(secondDrawer).queryByText(/^board updated\.$/i)).not.toBeInTheDocument()
    expect(within(secondDrawer).getByLabelText(/board name/i)).toBeDisabled()
    expect(within(secondBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()

    await act(async () => {
      resolveSecondUpdate(new Response(null, { status: 204 }))
      await secondUpdatePromise
    })

    expect(await within(secondDrawer).findByRole('status')).toHaveTextContent(/board updated/i)
  })

  it('/projects/:id ignores stale same-board saves after reopening the drawer', async () => {
    let resolveFirstUpdate: (response: Response) => void = () => undefined
    const firstUpdatePromise = new Promise<Response>((resolve) => {
      resolveFirstUpdate = resolve
    })
    let resolveSecondUpdate: (response: Response) => void = () => undefined
    const secondUpdatePromise = new Promise<Response>((resolve) => {
      resolveSecondUpdate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 3 }))
      .mockReturnValueOnce(firstUpdatePromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Fresh delivery details.',
        version: 8,
      }))
      .mockReturnValueOnce(secondUpdatePromise)
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'First Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Second Delivery Board',
        description: 'Fresh delivery details.',
        version: 9,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Second Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'First Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /delivery board/i }))

    const reopenedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expect(within(reopenedDrawer).getByText(/fresh delivery details/i)).toBeInTheDocument()

    const reopenedBoardActions = within(reopenedDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board name/i), {
      target: { value: 'Second Delivery Board' },
    })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(within(reopenedDrawer).getByLabelText(/board name/i)).toBeDisabled()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()

    await act(async () => {
      resolveFirstUpdate(new Response(null, { status: 204 }))
      await firstUpdatePromise
    })

    await waitFor(() => {
      expect(within(reopenedDrawer).getByLabelText(/board name/i)).toHaveValue('Second Delivery Board')
    })
    expect(within(reopenedDrawer).getByLabelText(/board name/i)).toBeDisabled()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeDisabled()
    expect(within(reopenedDrawer).queryByText(/^board updated\.$/i)).not.toBeInTheDocument()

    await act(async () => {
      resolveSecondUpdate(new Response(null, { status: 204 }))
      await secondUpdatePromise
    })

    expect(await within(reopenedDrawer).findByRole('status')).toHaveTextContent(/board updated/i)
  })

  it('/projects/:id ignores stale same-board save failures after reopening the drawer', async () => {
    let resolveFirstUpdate: (response: Response) => void = () => undefined
    const firstUpdatePromise = new Promise<Response>((resolve) => {
      resolveFirstUpdate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 3 }))
      .mockReturnValueOnce(firstUpdatePromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Fresh delivery details.',
        version: 8,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'First Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /delivery board/i }))

    const reopenedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expect(within(reopenedDrawer).getByText(/fresh delivery details/i)).toBeInTheDocument()

    const reopenedBoardActions = within(reopenedDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board name/i), {
      target: { value: 'Current Draft Board' },
    })
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board description/i), {
      target: { value: 'Unsaved current draft.' },
    })

    await act(async () => {
      resolveFirstUpdate(await jsonResponse(
        { error: 'Original save failed.' },
        { status: 409, statusText: 'Conflict' },
      ))
      await firstUpdatePromise
    })

    await waitFor(() => {
      expect(within(reopenedDrawer).getByLabelText(/board name/i)).toHaveValue('Current Draft Board')
    })
    expect(within(reopenedDrawer).getByLabelText(/board description/i)).toHaveValue('Unsaved current draft.')
    expect(within(reopenedDrawer).queryByText(/original save failed/i)).not.toBeInTheDocument()
    expect(within(reopenedDrawer).queryByText(/unable to update board/i)).not.toBeInTheDocument()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeInTheDocument()
  })

  it('/projects/:id skips stale board save reloads after board pagination changes', async () => {
    let resolveUpdate: (response: Response) => void = () => undefined
    const updatePromise = new Promise<Response>((resolve) => {
      resolveUpdate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        totalCount: 21,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockReturnValueOnce(updatePromise)
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
            name: 'Release Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 3,
          },
        ],
        page: 2,
        totalCount: 21,
        totalPages: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 1 of 2 - 21 boards/i)

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))
    fireEvent.click(within(drawer).getByRole('button', { name: /close board details/i }))

    fireEvent.click(
      within(screen.getByRole('navigation', { name: /board pagination/i }))
        .getByRole('button', { name: /^next$/i }),
    )

    expect(await screen.findByText(/release board/i)).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 2 of 2 - 21 boards/i)

    await act(async () => {
      resolveUpdate(new Response(null, { status: 204 }))
      await updatePromise
    })

    expect(screen.getByText(/release board/i)).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 2 of 2 - 21 boards/i)

    const pageOneBoardLoads = fetcher.mock.calls.filter(([url, init]) =>
      String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/project-list?page=1&pageSize=20') &&
      init?.method === 'GET')
    const pageTwoBoardLoads = fetcher.mock.calls.filter(([url, init]) =>
      String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/project-list?page=2&pageSize=20') &&
      init?.method === 'GET')

    expect(pageOneBoardLoads).toHaveLength(1)
    expect(pageTwoBoardLoads).toHaveLength(1)
  })

  it('/projects/:id ignores stale post-save detail refreshes after reopening the same board', async () => {
    let resolvePostSaveRefresh: (response: Response) => void = () => undefined
    const postSaveRefreshPromise = new Promise<Response>((resolve) => {
      resolvePostSaveRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 3 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockReturnValueOnce(postSaveRefreshPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Fresh delivery details.',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(firstDrawer).findByRole('status')).toHaveTextContent(/board updated/i)

    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /delivery board/i }))

    const reopenedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expect(within(reopenedDrawer).getByText(/fresh delivery details/i)).toBeInTheDocument()

    const reopenedBoardActions = within(reopenedDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board name/i), {
      target: { value: 'Current Draft Board' },
    })
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board description/i), {
      target: { value: 'Unsaved current draft.' },
    })

    await act(async () => {
      resolvePostSaveRefresh(await boardDetailsResponse({
        name: 'Stale Post Save Board',
        description: 'Stale post-save details.',
        version: 4,
      }))
      await postSaveRefreshPromise
    })

    await waitFor(() => {
      expect(within(reopenedDrawer).getByLabelText(/board name/i)).toHaveValue('Current Draft Board')
    })
    expect(within(reopenedDrawer).getByLabelText(/board description/i)).toHaveValue('Unsaved current draft.')
    expect(screen.queryByRole('dialog', { name: /stale post save board/i })).not.toBeInTheDocument()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeInTheDocument()
  })

  it('/projects/:id ignores stale manual board detail refreshes after another board is opened', async () => {
    let resolveManualRefresh: (response: Response) => void = () => undefined
    const manualRefreshPromise = new Promise<Response>((resolve) => {
      resolveManualRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board details refresh unavailable.' },
        { status: 503, statusText: 'Service Unavailable' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
          {
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
            name: 'Retrospective Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 1,
          },
        ],
        totalCount: 2,
      }))
      .mockReturnValueOnce(manualRefreshPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        name: 'Retrospective Board',
        description: 'Review the sprint.',
        startDate: null,
        endDate: null,
        status: 'NotStarted',
        isActive: true,
        version: 3,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(firstDrawer).findByRole('alert')).toHaveTextContent(
      /board updated, but board details could not be refreshed/i,
    )
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /refresh board details/i }))
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /retrospective board/i }))

    const secondDrawer = await screen.findByRole('dialog', { name: /retrospective board/i })
    expect(within(secondDrawer).getByText(/review the sprint/i)).toBeInTheDocument()

    await act(async () => {
      resolveManualRefresh(await boardDetailsResponse({
        name: 'Updated Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 8,
      }))
      await manualRefreshPromise
    })

    await waitFor(() => {
      expect(screen.getByRole('dialog', { name: /retrospective board/i })).toBeInTheDocument()
    })
    expect(screen.queryByRole('dialog', { name: /updated delivery board/i })).not.toBeInTheDocument()
    expect(within(secondDrawer).queryByText(/coordinate delivery tasks/i)).not.toBeInTheDocument()
    const secondBoardActions = within(secondDrawer).getByRole('navigation', { name: /board actions/i })
    expect(within(secondBoardActions).getByRole('button', { name: /edit board/i })).not.toBeDisabled()
    expect(within(secondBoardActions).getByRole('button', { name: /deactivate board/i })).not.toBeDisabled()
  })

  it('/projects/:id ignores stale same-board manual refreshes after reopening the drawer', async () => {
    let resolveManualRefresh: (response: Response) => void = () => undefined
    const manualRefreshPromise = new Promise<Response>((resolve) => {
      resolveManualRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board details refresh unavailable.' },
        { status: 503, statusText: 'Service Unavailable' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockReturnValueOnce(manualRefreshPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Fresh delivery details.',
        version: 8,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const firstBoardActions = within(firstDrawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(firstDrawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(firstBoardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(firstDrawer).findByRole('alert')).toHaveTextContent(
      /board updated, but board details could not be refreshed/i,
    )

    fireEvent.click(within(firstDrawer).getByRole('button', { name: /refresh board details/i }))
    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /delivery board/i }))

    const reopenedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expect(within(reopenedDrawer).getByText(/fresh delivery details/i)).toBeInTheDocument()

    const reopenedBoardActions = within(reopenedDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board name/i), {
      target: { value: 'Current Draft Board' },
    })
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board description/i), {
      target: { value: 'Unsaved current draft.' },
    })

    await act(async () => {
      resolveManualRefresh(await boardDetailsResponse({
        name: 'Stale Manual Refresh Board',
        description: 'Stale manual refresh details.',
        version: 7,
      }))
      await manualRefreshPromise
    })

    await waitFor(() => {
      expect(within(reopenedDrawer).getByLabelText(/board name/i)).toHaveValue('Current Draft Board')
    })
    expect(within(reopenedDrawer).getByLabelText(/board description/i)).toHaveValue('Unsaved current draft.')
    expect(screen.queryByRole('dialog', { name: /stale manual refresh board/i })).not.toBeInTheDocument()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after a manual board refresh access 404', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board details refresh unavailable.' },
        { status: 503, statusText: 'Service Unavailable' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Updated Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false, isActiveMember: false }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(drawer).getByLabelText(/board name/i), {
      target: { value: 'Updated Delivery Board' },
    })
    fireEvent.click(within(boardActions).getByRole('button', { name: /confirm board changes/i }))

    expect(await within(drawer).findByRole('alert')).toHaveTextContent(
      /board updated, but board details could not be refreshed/i,
    )

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('list', { name: /project boards/i })).not.toBeInTheDocument()
  })

  it('/projects/:id clears stale board loading state when closing before details load', async () => {
    let resolveFirstBoardDetails: (response: Response) => void = () => undefined
    const firstBoardDetailsPromise = new Promise<Response>((resolve) => {
      resolveFirstBoardDetails = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockReturnValueOnce(firstBoardDetailsPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        name: 'Retrospective Board',
        description: 'Review the sprint.',
        startDate: null,
        endDate: null,
        status: 'NotStarted',
        isActive: false,
        version: 3,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })

    expect(within(firstDrawer).getByText(/loading board/i)).toBeInTheDocument()

    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /retrospective board/i }))

    const secondDrawer = await screen.findByRole('dialog', { name: /retrospective board/i })
    expect(within(secondDrawer).getByText(/review the sprint/i)).toBeInTheDocument()

    await act(async () => {
      resolveFirstBoardDetails(await boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
      }))
      await firstBoardDetailsPromise
    })

    await waitFor(() => {
      expect(screen.getByRole('dialog', { name: /retrospective board/i })).toBeInTheDocument()
    })
    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(within(secondDrawer).queryByText(/coordinate delivery tasks/i)).not.toBeInTheDocument()
  })

  it('/projects/:id ignores stale same-board details loads after reopening the drawer', async () => {
    let resolveFirstBoardDetails: (response: Response) => void = () => undefined
    const firstBoardDetailsPromise = new Promise<Response>((resolve) => {
      resolveFirstBoardDetails = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockReturnValueOnce(firstBoardDetailsPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Fresh delivery details.',
        version: 8,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const firstDrawer = await screen.findByRole('dialog', { name: /delivery board/i })

    expect(within(firstDrawer).getByText(/loading board/i)).toBeInTheDocument()

    fireEvent.click(within(firstDrawer).getByRole('button', { name: /close board details/i }))
    fireEvent.click(screen.getByRole('button', { name: /delivery board/i }))

    const reopenedDrawer = await screen.findByRole('dialog', { name: /delivery board/i })
    expect(within(reopenedDrawer).getByText(/fresh delivery details/i)).toBeInTheDocument()

    const reopenedBoardActions = within(reopenedDrawer).getByRole('navigation', { name: /board actions/i })
    fireEvent.click(within(reopenedBoardActions).getByRole('button', { name: /edit board/i }))
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board name/i), {
      target: { value: 'Current Draft Board' },
    })
    fireEvent.change(within(reopenedDrawer).getByLabelText(/board description/i), {
      target: { value: 'Unsaved current draft.' },
    })

    await act(async () => {
      resolveFirstBoardDetails(await boardDetailsResponse({
        name: 'Stale Delivery Board',
        description: 'Stale delivery details.',
        version: 3,
      }))
      await firstBoardDetailsPromise
    })

    await waitFor(() => {
      expect(within(reopenedDrawer).getByLabelText(/board name/i)).toHaveValue('Current Draft Board')
    })
    expect(within(reopenedDrawer).getByLabelText(/board description/i)).toHaveValue('Unsaved current draft.')
    expect(screen.queryByRole('dialog', { name: /stale delivery board/i })).not.toBeInTheDocument()
    expect(within(reopenedBoardActions).getByRole('button', { name: /confirm board changes/i })).toBeInTheDocument()
  })

  it('/projects/:id lets project owners deactivate boards from the drawer action rail', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })

    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByText(/board deactivated/i)).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    const boardList = screen.getByRole('list', { name: /project boards/i })
    expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(within(boardList).queryByText(/in progress/i)).not.toBeInTheDocument()

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa?version=7',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/projects/:id keeps the board drawer open while deactivate confirmation is active', async () => {
    let resolveDeactivateBoard: (response: Response) => void = () => undefined
    const deactivateBoardPromise = new Promise<Response>((resolve) => {
      resolveDeactivateBoard = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
      .mockReturnValueOnce(deactivateBoardPromise)
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })

    fireEvent.click(within(drawer).getByRole('button', { name: /close board details/i }))

    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    expect(screen.getByRole('alertdialog', { name: /deactivate board/i })).toBeInTheDocument()

    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))
    fireEvent.click(within(drawer).getByRole('button', { name: /close board details/i }))

    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    expect(screen.getByRole('alertdialog', { name: /deactivate board/i })).toBeInTheDocument()

    await act(async () => {
      resolveDeactivateBoard(new Response(null, { status: 204 }))
      await deactivateBoardPromise
    })

    expect(await screen.findByText(/board deactivated/i)).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
  })

  it('/projects/:id lets project owners deactivate boards from the board list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i })
    const deliveryBoardCard = within(boardList).getByText(/delivery board/i).closest('li')
    expect(deliveryBoardCard).not.toBeNull()
    fireEvent.click(within(deliveryBoardCard as HTMLElement).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })

    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByText(/board deactivated/i)).toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/drawer',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa?version=7',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/projects/:id reloads board list state after a stale list deactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 7,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 8,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i })
    const deliveryBoardCard = within(boardList).getByText(/delivery board/i).closest('li')
    expect(deliveryBoardCard).not.toBeNull()
    fireEvent.click(within(deliveryBoardCard as HTMLElement).getByRole('button', { name: /deactivate board/i }))
    let confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })

    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/board is inactive/i)
    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /refresh board details/i })).not.toBeInTheDocument()

    fireEvent.click(within(deliveryBoardCard as HTMLElement).getByRole('button', { name: /reactivate board/i }))
    confirmation = await screen.findByRole('alertdialog', { name: /reactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^reactivate$/i }))

    expect(await screen.findByText(/board reactivated/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/reactivate?version=8',
      expect.objectContaining({ method: 'PATCH' }),
    )
  })

  it('/projects/:id reloads board list state after a stale list reactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: true,
        status: 'InProgress',
        version: 7,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is active.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: true,
        status: 'InProgress',
        version: 8,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const boardList = await screen.findByRole('list', { name: /project boards/i })
    let deliveryBoardCard = within(boardList).getByText(/delivery board/i).closest('li')
    expect(deliveryBoardCard).not.toBeNull()
    fireEvent.click(within(deliveryBoardCard as HTMLElement).getByRole('button', { name: /reactivate board/i }))
    let confirmation = await screen.findByRole('alertdialog', { name: /reactivate board/i })

    fireEvent.click(within(confirmation).getByRole('button', { name: /^reactivate$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/board is active/i)
    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(within(boardList).getByText(/^active$/i)).toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /refresh board details/i })).not.toBeInTheDocument()

    deliveryBoardCard = within(boardList).getByText(/delivery board/i).closest('li')
    expect(deliveryBoardCard).not.toBeNull()
    fireEvent.click(within(deliveryBoardCard as HTMLElement).getByRole('button', { name: /deactivate board/i }))
    confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByText(/board deactivated/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa?version=8',
      expect.objectContaining({ method: 'DELETE' }),
    )
  })

  it('/projects/:id lets project owners reactivate boards from the drawer action rail', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 7,
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: true,
        status: 'InProgress',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /reactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /reactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^reactivate$/i }))

    expect(await screen.findByText(/board reactivated/i)).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    expect(within(drawer).getByText(/^active$/i)).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /deactivate board/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/reactivate?version=7',
      expect.objectContaining({ method: 'PATCH' }),
    )
  })

  it('/projects/:id requires refreshing board details after an active board reactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        version: 7,
      }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is active.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
        status: 'InProgress',
        isActive: true,
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /reactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /reactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^reactivate$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog', { name: /reactivate board/i })).not.toBeInTheDocument()
    })
    expect(within(drawer).getByRole('alert')).toHaveTextContent(/board is active/i)
    expect(within(drawer).getByRole('button', { name: /refresh board details/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /reactivate board/i })).toBeDisabled()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(drawer).getByText(/^active$/i)).toBeInTheDocument()
    })
    const activeBoardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    expect(within(activeBoardActions).getByRole('link', { name: /open board/i })).toBeInTheDocument()
    expect(within(activeBoardActions).getByRole('button', { name: /edit board/i })).toBeInTheDocument()
    expect(within(activeBoardActions).getByRole('button', { name: /deactivate board/i })).toBeInTheDocument()
    expect(within(activeBoardActions).queryByRole('button', { name: /reactivate board/i })).not.toBeInTheDocument()
  })

  it('/projects/:id requires refreshing board details after a stale version deactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board was modified by another user.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    let confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog', { name: /deactivate board/i })).not.toBeInTheDocument()
    })
    expect(within(drawer).getByRole('alert')).toHaveTextContent(/board was modified by another user/i)
    expect(within(drawer).getByRole('button', { name: /refresh board details/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /deactivate board/i })).toBeDisabled()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(boardActions).getByRole('button', { name: /deactivate board/i })).not.toBeDisabled()
    })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    await waitFor(() => {
      const secondDeactivateCall = fetcher.mock.calls.find(([url, init]) =>
        String(url).endsWith('/api/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa?version=8') &&
        init?.method === 'DELETE')

      expect(secondDeactivateCall).toBeTruthy()
    })
  })

  it('/projects/:id requires refreshing board details after an inactive board deactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(boardDetailsResponse({
        name: 'Delivery Board',
        description: 'Coordinate delivery tasks.',
        status: 'InProgress',
        isActive: false,
        version: 8,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: false,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog', { name: /deactivate board/i })).not.toBeInTheDocument()
    })
    expect(within(drawer).getByRole('alert')).toHaveTextContent(/board is inactive/i)
    expect(within(drawer).getByRole('button', { name: /refresh board details/i })).toBeInTheDocument()
    expect(within(boardActions).getByRole('button', { name: /deactivate board/i })).toBeDisabled()

    fireEvent.click(within(drawer).getByRole('button', { name: /refresh board details/i }))

    await waitFor(() => {
      expect(within(drawer).getByText(/^inactive$/i)).toBeInTheDocument()
    })
    const inactiveBoardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    expect(within(inactiveBoardActions).getByRole('link', { name: /open board/i })).toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /edit board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).getByRole('button', { name: /reactivate board/i })).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog', { name: /deactivate board/i })).not.toBeInTheDocument()
    fireEvent.click(within(drawer).getByRole('button', { name: /close board details/i }))

    const boardList = screen.getByRole('list', { name: /project boards/i })
    expect(within(boardList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(within(boardList).queryByText(/in progress/i)).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after an inactive project board deactivate conflict', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project is inactive.' },
        { status: 409, statusText: 'Conflict' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog', { name: /deactivate board/i })).not.toBeInTheDocument()
    })

    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    expect(within(drawer).getByRole('alert')).toHaveTextContent(/project is inactive/i)
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    })
    expect(within(boardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(within(boardActions).queryByRole('button', { name: /reactivate board/i })).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project state after a board deactivate ownership 404', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog', { name: /deactivate board/i })).not.toBeInTheDocument()
    })

    expect(screen.getByRole('dialog', { name: /delivery board/i })).toBeInTheDocument()
    expect(within(drawer).getByRole('alert')).toHaveTextContent(/could not be found/i)
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    })
    expect(within(boardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(within(boardActions).queryByRole('button', { name: /reactivate board/i })).not.toBeInTheDocument()
  })

  it('/projects/:id clears stale project controls when preserved board refresh loses project access', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({ version: 7 }))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Board not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
      .mockResolvedValueOnce(jsonResponse(
        { error: 'Project not found.' },
        { status: 404, statusText: 'Not Found' },
      ))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })
    const boardActions = within(drawer).getByRole('navigation', { name: /board actions/i })

    fireEvent.click(within(boardActions).getByRole('button', { name: /deactivate board/i }))
    const confirmation = await screen.findByRole('alertdialog', { name: /deactivate board/i })
    fireEvent.click(within(confirmation).getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByText(/project unavailable/i)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^create board$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: /delivery board/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /deactivate project/i })).not.toBeInTheDocument()
  })

  it('/projects/:id uses loaded board details before showing drawer status actions', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            name: 'Delivery Board',
            startDate: '2026-05-01T00:00:00Z',
            endDate: '2026-06-01T00:00:00Z',
            status: 'InProgress',
            isActive: true,
            taskCount: 12,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(boardDetailsResponse({
        isActive: false,
        status: 'InProgress',
        deactivatedAt: '2026-05-20T00:00:00Z',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /delivery board/i }))
    const drawer = await screen.findByRole('dialog', { name: /delivery board/i })

    expect(within(drawer).queryByText(/in progress/i)).not.toBeInTheDocument()
    expect(within(drawer).getByText(/^inactive$/i)).toBeInTheDocument()
    const inactiveBoardActions = within(drawer).getByRole('navigation', { name: /board actions/i })
    expect(within(inactiveBoardActions).getByRole('link', { name: /open board/i })).toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /edit board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).queryByRole('button', { name: /deactivate board/i })).not.toBeInTheDocument()
    expect(within(inactiveBoardActions).getByRole('button', { name: /reactivate board/i })).toBeInTheDocument()
  })

  it('/projects/:id paginates project boards', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse({
        totalCount: 21,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [
          {
            id: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
            name: 'Release Board',
            startDate: null,
            endDate: null,
            status: 'NotStarted',
            isActive: true,
            taskCount: 3,
          },
        ],
        page: 2,
        totalCount: 21,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectBoardsResponse({
        pageSize: 50,
        totalCount: 21,
        totalPages: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 1 of 2 - 21 boards/i)

    fireEvent.click(
      within(screen.getByRole('navigation', { name: /board pagination/i }))
        .getByRole('button', { name: /^next$/i }),
    )

    expect(await screen.findByText(/release board/i)).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 2 of 2 - 21 boards/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/project-list?page=2&pageSize=20',
      expect.objectContaining({ method: 'GET' }),
    )

    fireEvent.change(within(screen.getByRole('navigation', { name: /board pagination/i })).getByLabelText(/items per page/i), {
      target: { value: '50' },
    })

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: /board pagination/i }))
      .toHaveTextContent(/page 1 of 1 - 21 boards/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/boards/project-list?page=1&pageSize=50',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id shows a board loading state while boards are loading', async () => {
    let resolveBoards!: (response: Response) => void
    const boardsPromise = new Promise<Response>((resolve) => {
      resolveBoards = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockReturnValueOnce(boardsPromise)
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/loading boards/i)).toBeInTheDocument()

    await act(async () => {
      resolveBoards(projectBoardsResponse())
      await boardsPromise
    })

    expect(await screen.findByText(/delivery board/i)).toBeInTheDocument()
  })

  it('/projects/:id shows an empty board state when the project has no boards', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectBoardsResponse({
        items: [],
        totalCount: 0,
        totalPages: 0,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /no boards yet/i }))
      .toBeInTheDocument()
    expect(screen.queryByRole('list', { name: /project boards/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('list', { name: /board layout preview/i })).not.toBeInTheDocument()
    expect(screen.queryByText(/sprint planning board/i)).not.toBeInTheDocument()
  })

  it('/projects/:id shows an error state when boards cannot be loaded', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Board service unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /boards unavailable/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent(/board service unavailable/i)
  })

  it('/projects/:id displays inactive lifecycle information', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(
      await within(await screen.findByLabelText(/project status/i)).findByText(/^inactive$/i),
    ).toBeInTheDocument()
    expect(screen.getByText(/deactivated at/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /project owner/i })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^boards$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /go to board section/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^members$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /go to member section/i })).not.toBeInTheDocument()
  })

  it('/projects/:id keeps the member list visible for inactive project owners', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /^members$/i })).toBeInTheDocument()
    const memberList = await screen.findByRole('list', { name: /project members/i })
    expect(within(memberList).getByText(/ada owner/i)).toBeInTheDocument()
    expect(within(memberList).getByText(/former member/i)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^add member$/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^remove$/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^reactivate$/i }))
      .not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id shows a not-found state for inaccessible projects', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project not found.' },
          { status: 404, statusText: 'Not Found' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/99999999-9999-9999-9999-999999999999')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /this project could not be loaded/i,
    )
    expect(screen.queryByRole('heading', { name: /^project$/i })).not.toBeInTheDocument()
    expect(screen.queryByText(/project overview details/i)).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: /go back/i })).toHaveAttribute(
      'href',
      '/projects',
    )
  })

  it('/projects/:id redirects unauthenticated visitors to login', async () => {
    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
  })

  it('/projects/:id/members displays member roles and membership state', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^members$/i }))
      .toBeInTheDocument()
    expect(screen.getByText(/former member/i)).toBeInTheDocument()
    expect(screen.getByRole('list', { name: /project members/i }).textContent)
      .toMatch(/Ada Owner[\s\S]*Former Member/)
    expect(screen.getByText(/ada@example\.com/i)).toBeInTheDocument()
    expect(screen.getByText(/former@example\.com/i)).toBeInTheDocument()
    expect(screen.getByText(/^owner$/i)).toBeInTheDocument()
    expect(screen.getByText(/^member$/i)).toBeInTheDocument()
    expect(screen.getByText(/^Joined April 1, 2026$/i)).toBeInTheDocument()
    expect(screen.getByText(/^Left April 10, 2026$/i)).toBeInTheDocument()
    const memberList = screen.getByRole('list', { name: /project members/i })
    expect(within(memberList).getByText(/^active$/i)).toBeInTheDocument()
    expect(within(memberList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id/members opens a member details drawer from a member card', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    fireEvent.click(await screen.findByRole('button', { name: /former member/i }))

    const drawer = await screen.findByRole('dialog', { name: /former member/i })
    expect(within(drawer).getByLabelText(/member facts/i)).toHaveTextContent(
      /former@example\.com/i,
    )
    expect(within(drawer).getByLabelText(/member facts/i)).toHaveTextContent(
      /april 10, 2026/i,
    )
    expect(within(drawer).getByRole('button', { name: /^reactivate$/i }))
      .toBeInTheDocument()

    const reactivateButton = within(drawer).getByRole('button', { name: /^reactivate$/i })
    reactivateButton.focus()
    fireEvent.click(reactivateButton)

    expect(screen.getByRole('dialog', { name: /former member/i })).toBeInTheDocument()
    const confirmation = screen.getByRole('alertdialog', { name: /reactivate member/i })
    const cancelButton = within(confirmation).getByRole('button', { name: /^cancel$/i })
    const confirmButton = within(confirmation).getByRole('button', { name: /^reactivate$/i })
    await waitFor(() => {
      expect(confirmButton).toHaveFocus()
    })

    fireEvent.keyDown(confirmButton, { key: 'Tab', shiftKey: true })
    expect(cancelButton).toHaveFocus()

    fireEvent.keyDown(cancelButton, { key: 'Tab' })
    expect(confirmButton).toHaveFocus()

    fireEvent.keyDown(cancelButton, { key: 'Escape' })
    expect(screen.queryByRole('alertdialog', { name: /reactivate member/i })).not.toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: /former member/i })).toBeInTheDocument()
  })

  it('/projects/:id/members keeps drawer focus restore through member data refreshes', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let resolveSearch!: (response: Response) => void
    const searchPromise = new Promise<Response>((resolve) => {
      resolveSearch = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockReturnValueOnce(searchPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    const adaCardButton = await screen.findByRole('button', { name: /ada owner/i })
    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'ada' },
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    fireEvent.click(adaCardButton)
    expect(await screen.findByRole('dialog', { name: /ada owner/i })).toBeInTheDocument()

    await act(async () => {
      resolveSearch(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 1,
      }))
      await searchPromise
      await vi.advanceTimersByTimeAsync(0)
    })

    expectDrawerReturnAction(screen.getByRole('dialog'), 'Close member details')
    fireEvent.click(screen.getByRole('button', { name: /close member details/i }))

    await waitFor(() => {
      expect(adaCardButton).toHaveFocus()
    })
  })

  it('/projects/:id/members middle-truncates long email addresses on cards', async () => {
    const longEmail = 'refractoryrefactoryrefactoryrefactory@kanban.com'
    const longDomainEmail = 'short@refractorykanbanworkspace.com'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'long-email-member',
            displayName: 'Long Email Member',
            userName: 'long-email-member',
            email: longEmail,
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'long-domain-member',
            displayName: 'Long Domain Member',
            userName: 'long-domain-member',
            email: longDomainEmail,
            projectRole: 'Member',
            joinedAt: '2026-04-04T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText('ref...@kanban.com')).toBeInTheDocument()
    expect(screen.getByText('short@ref....com')).toBeInTheDocument()
    expect(screen.queryByText(longEmail)).not.toBeInTheDocument()
    expect(screen.queryByText(longDomainEmail)).not.toBeInTheDocument()
  })

  it('/projects/:id/members hides management actions for inactive project owners', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^add member$/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^remove$/i }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^reactivate$/i }))
      .not.toBeInTheDocument()
  })

  it('/projects/:id/members filters the current member list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: '2026-04-10T00:00:00Z',
            isActive: false,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getByText(/former member/i)).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'former' },
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all&search=former',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    expect(screen.queryByText(/ada owner/i)).not.toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'active' },
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all&search=active',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.queryByText(/former member/i)).not.toBeInTheDocument()
  })

  it('/projects/:id/members keeps current member cards visible while search reloads', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let resolveSearch!: (response: Response) => void
    const searchPromise = new Promise<Response>((resolve) => {
      resolveSearch = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockReturnValueOnce(searchPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getByText(/former member/i)).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'former' },
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all&search=former',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(screen.getByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.getByText(/former member/i)).toBeInTheDocument()

    await act(async () => {
      resolveSearch(projectMembersResponse({
        items: [
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: '2026-04-10T00:00:00Z',
            isActive: false,
          },
        ],
        totalCount: 1,
      }))
      await searchPromise
    })

    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    expect(screen.queryByText(/ada owner/i)).not.toBeInTheDocument()
  })

  it('/projects/:id/members clears the selected member when filtering removes it', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: '2026-04-10T00:00:00Z',
            isActive: false,
          },
        ],
        totalCount: 1,
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    fireEvent.click(await screen.findByRole('button', { name: /ada owner/i }))
    expect(await screen.findByRole('dialog', { name: /ada owner/i })).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'former' },
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: /ada owner/i })).not.toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'active' },
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(400)
    })

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: /ada owner/i })).not.toBeInTheDocument()
  })

  it.each([
    ['Grace Hopper', 'Grace Hopper'],
    [null, 'grace'],
    ['  ', 'grace'],
  ])('/projects/:id/members shows display name %j or username above the email', async (displayName, label) => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(availableProjectUsersResponse({
        items: [{ id: 'grace-user', displayName, userName: 'grace', email: 'grace@example.com' }],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')
    fireEvent.click(await screen.findByRole('button', { name: /^add member$/i }))
    fireEvent.change(screen.getByLabelText(/find users to add/i), { target: { value: 'gr' } })
    const add = await screen.findByRole('button', { name: `Add ${label} to pending members` })
    const available = screen.getByRole('list', { name: 'Available users' })
    expect(available.querySelector('strong')).toHaveTextContent(label!)
    expect(within(available).getByText('grace@example.com')).toBeInTheDocument()
    fireEvent.click(add)
    const pending = screen.getByRole('list', { name: /pending members to add/i })
    expect(pending.querySelector('strong')).toHaveTextContent(label!)
    expect(within(pending).getByText('grace@example.com')).toBeInTheDocument()
  })

  it('/projects/:id/members lets owners bulk add selected users from a modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(availableProjectUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        results: [
          { userId: 'grace-user', status: 'Added' },
          { userId: 'alan-user', status: 'Added' },
        ],
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'alan-user',
            displayName: 'Alan Turing',
            userName: 'alan',
            email: 'alan@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^add member$/i }))
    expect(screen.getByRole('dialog', { name: /^add member$/i })).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/find users to add/i), {
      target: { value: 'gr' },
    })

    expect(await screen.findByText(/grace hopper/i)).toBeInTheDocument()
    expect(screen.getByText(/alan turing/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /add grace hopper to pending members/i }))
    fireEvent.click(screen.getByRole('button', { name: /add alan turing to pending members/i }))
    expect(screen.getByRole('list', { name: /pending members to add/i }))
      .toHaveTextContent(/grace hopper/i)
    expect(screen.getByRole('list', { name: /pending members to add/i }))
      .toHaveTextContent(/alan turing/i)
    fireEvent.click(screen.getByRole('button', { name: /confirm add \(2\)/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/2 members added/i)
    expect(screen.queryByRole('dialog', { name: /^add member$/i })).not.toBeInTheDocument()
    expect(screen.getByText(/grace@example\.com/i)).toBeInTheDocument()
    expect(screen.getByText(/alan@example\.com/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/available-users?page=1&pageSize=8&search=gr',
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/bulk',
      expect.objectContaining({
        body: JSON.stringify({ userIds: ['grace-user', 'alan-user'] }),
        method: 'POST',
      }),
    )
    expect(fetcher).toHaveBeenCalledTimes(7)
  })

  it('/projects/:id/members surfaces duplicate add validation without refreshing', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(availableProjectUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        results: [
          { userId: 'grace-user', status: 'AlreadyMember' },
        ],
      }))
      .mockResolvedValueOnce(availableProjectUsersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^add member$/i }))
    fireEvent.change(screen.getByLabelText(/find users to add/i), {
      target: { value: 'grace' },
    })
    fireEvent.click(await screen.findByRole('button', { name: /add grace hopper to pending members/i }))
    fireEvent.click(screen.getByRole('button', { name: /confirm add \(1\)/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/some selected users/i)
    expect(screen.getByRole('list', { name: /pending members to add/i }))
      .toHaveTextContent(/already a member/i)
    expect(screen.queryByRole('list', { name: /bulk add results/i }))
      .not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledTimes(7)
  })

  it('/projects/:id/members surfaces membership conflict responses', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(availableProjectUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        results: [
          { userId: 'grace-user', status: 'Conflict' },
        ],
      }))
      .mockResolvedValueOnce(availableProjectUsersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^add member$/i }))
    fireEvent.change(screen.getByLabelText(/find users to add/i), {
      target: { value: 'grace' },
    })
    fireEvent.click(await screen.findByRole('button', { name: /add grace hopper to pending members/i }))
    fireEvent.click(screen.getByRole('button', { name: /confirm add \(1\)/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/some selected users/i)
    expect(screen.getByRole('list', { name: /pending members to add/i }))
      .toHaveTextContent(/membership conflict/i)
    expect(screen.queryByRole('list', { name: /bulk add results/i }))
      .not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledTimes(7)
  })

  it('/projects/:id/members reactivates pending add users that require reactivation', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(availableProjectUsersResponse())
      .mockResolvedValueOnce(jsonResponse({
        results: [
          { userId: 'grace-user', status: 'ReactivateRequired' },
        ],
      }))
      .mockResolvedValueOnce(availableProjectUsersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(availableProjectUsersResponse({ items: [], totalCount: 0 }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^add member$/i }))
    fireEvent.change(screen.getByLabelText(/find users to add/i), {
      target: { value: 'grace' },
    })
    fireEvent.click(await screen.findByRole('button', { name: /add grace hopper to pending members/i }))
    fireEvent.click(screen.getByRole('button', { name: /confirm add \(1\)/i }))

    expect(await screen.findByText(/needs reactivation/i)).toBeInTheDocument()
    fireEvent.click(
      within(screen.getByRole('list', { name: /pending members to add/i }))
        .getByRole('button', { name: /^reactivate$/i }),
    )

    expect(await screen.findByRole('status')).toHaveTextContent(/grace hopper reactivated/i)
    expect(screen.queryByRole('list', { name: /pending members to add/i }))
      .not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/grace-user/reactivate',
      expect.objectContaining({ method: 'PATCH' }),
    )
  })

  it('/projects/:id/members stacks remove notifications and quietly refreshes the list', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'alan-user',
            displayName: 'Alan Turing',
            userName: 'alan',
            email: 'alan@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-02T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: '2026-05-23T00:00:00Z',
            isActive: false,
          },
          {
            userId: 'alan-user',
            displayName: 'Alan Turing',
            userName: 'alan',
            email: 'alan@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-02T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: '2026-05-23T00:00:00Z',
            isActive: false,
          },
          {
            userId: 'alan-user',
            displayName: 'Alan Turing',
            userName: 'alan',
            email: 'alan@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-02T00:00:00Z',
            leftAt: '2026-05-23T00:00:00Z',
            isActive: false,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/grace hopper/i)).toBeInTheDocument()
    const graceCard = screen.getByText(/grace@example\.com/i).closest('li') as HTMLElement
    fireEvent.click(within(graceCard).getByRole('button', { name: /^remove$/i }))
    expect(screen.getByRole('alertdialog', { name: /remove member/i })).toBeInTheDocument()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /^remove$/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/grace hopper removed/i)
    expect(screen.getAllByRole('status')).toHaveLength(1)
    const memberList = screen.getByRole('list', { name: /project members/i })
    expect(within(memberList).getByText(/^inactive$/i)).toBeInTheDocument()
    expect(screen.getByText(/grace@example\.com/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/grace-user',
      expect.objectContaining({ method: 'DELETE' }),
    )
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(6))

    const alanCard = screen.getByText(/alan@example\.com/i).closest('li') as HTMLElement
    fireEvent.click(within(alanCard).getByRole('button', { name: /^remove$/i }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /^remove$/i }))

    await waitFor(() => expect(screen.getAllByRole('status')).toHaveLength(2))
    expect(screen.getAllByRole('status')[0]).toHaveTextContent(/grace hopper removed/i)
    expect(screen.getAllByRole('status')[1]).toHaveTextContent(/alan turing removed/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/alan-user',
      expect.objectContaining({ method: 'DELETE' }),
    )
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(8))
    expect(screen.queryByText(/loading members/i)).not.toBeInTheDocument()
  })

  it('/projects/:id/members ignores stale silent refresh responses after search changes', async () => {
    let resolveSilentRefresh!: (response: Response) => void
    const silentRefreshPromise = new Promise<Response>((resolve) => {
      resolveSilentRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockReturnValueOnce(silentRefreshPromise)
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/grace hopper/i)).toBeInTheDocument()
    const graceCard = screen.getByText(/grace@example\.com/i).closest('li') as HTMLElement
    fireEvent.click(within(graceCard).getByRole('button', { name: /^remove$/i }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /^remove$/i }))
    expect(await screen.findByRole('status')).toHaveTextContent(/grace hopper removed/i)

    fireEvent.change(screen.getByLabelText(/search users/i), {
      target: { value: 'ada' },
    })

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all&search=ada',
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(await screen.findByText(/ada owner/i)).toBeInTheDocument()
    expect(screen.queryByText(/grace@example\.com/i)).not.toBeInTheDocument()

    await act(async () => {
      resolveSilentRefresh(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-05-01T00:00:00Z',
            leftAt: '2026-05-23T00:00:00Z',
            isActive: false,
          },
        ],
      }))
      await silentRefreshPromise
    })

    expect(screen.queryByText(/grace@example\.com/i)).not.toBeInTheDocument()
    expect(screen.getByText(/ada@example\.com/i)).toBeInTheDocument()
  })

  it('/projects/:id/members reactivates inactive members and keeps the notification for five seconds', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    vi.useFakeTimers()
    fireEvent.click(screen.getByRole('button', { name: /^reactivate$/i }))
    const confirmation = screen.getByRole('alertdialog', { name: /reactivate member/i })
    await act(async () => {
      fireEvent.click(within(confirmation).getByRole('button', { name: /^reactivate$/i }))
      await Promise.resolve()
    })

    expect(screen.getByRole('status')).toHaveTextContent(/former member reactivated/i)
    expect(within(screen.getByRole('list', { name: /project members/i })).queryByText(/^inactive$/i))
      .not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^remove$/i }))
    expect(screen.getByRole('status')).toHaveTextContent(/former member reactivated/i)

    act(() => {
      vi.advanceTimersByTime(4999)
    })
    expect(screen.getByRole('status')).toHaveTextContent(/former member reactivated/i)

    act(() => {
      vi.advanceTimersByTime(1)
    })
    expect(screen.getByRole('status')).toHaveTextContent(/former member reactivated/i)

    act(() => {
      vi.advanceTimersByTime(1000)
    })
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
    vi.useRealTimers()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members/former-member/reactivate',
      expect.objectContaining({ method: 'PATCH' }),
    )
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(6))
    expect(screen.queryByText(/loading members/i)).not.toBeInTheDocument()
  })

  it('/projects/:id/members refreshes stale state when reactivation already happened elsewhere', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'User is already a member of this project.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'former-member',
            displayName: 'Former Member',
            userName: 'former-member',
            email: 'former@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^reactivate$/i }))
    fireEvent.click(within(screen.getByRole('alertdialog', { name: /reactivate member/i }))
      .getByRole('button', { name: /^reactivate$/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/already a member/i)
    expect(screen.queryByRole('alertdialog', { name: /reactivate member/i }))
      .not.toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: /project members/i })).queryByText(/^inactive$/i))
      .not.toBeInTheDocument()
    const formerMemberCard = screen.getByText(/former member/i).closest('li') as HTMLElement
    expect(within(formerMemberCard).getByText(/^active$/i)).toBeInTheDocument()
    expect(within(formerMemberCard).getByRole('button', { name: /^remove$/i })).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id/members shows loading, empty, and inaccessible states', async () => {
    let resolveMembers!: (response: Response) => void
    const membersPromise = new Promise<Response>((resolve) => {
      resolveMembers = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockReturnValueOnce(membersPromise)
    vi.stubGlobal('fetch', fetcher)

    const firstRender = renderRoute('/projects/11111111-1111-1111-1111-111111111111/members')

    expect(await screen.findByText(/loading members/i)).toBeInTheDocument()

    await act(async () => {
      resolveMembers(projectMembersResponse({
        items: [],
        totalCount: 0,
        totalPages: 0,
      }))
      await membersPromise
    })

    expect(await screen.findByRole('heading', { name: /no members yet/i }))
      .toBeInTheDocument()
    firstRender.unmount()

    const inaccessibleFetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project not found.' },
          { status: 404, statusText: 'Not Found' },
        ),
      )
    vi.stubGlobal('fetch', inaccessibleFetcher)

    renderRoute('/projects/99999999-9999-9999-9999-999999999999/members')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /this project could not be loaded/i,
    )
  })

  it('/projects/:id shows members with the full project details', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByText(/former member/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: /^members$/i })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /view members/i })).not.toBeInTheDocument()
  })

  it('/projects/:id hides members when the viewer is an inactive member of an active project', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        isActive: true,
        isOwner: false,
        isActiveMember: false,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /^launch roadmap$/i })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /^members$/i })).not.toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      expect.stringContaining('/members?'),
      expect.anything(),
    )
  })

  it('/projects/:id resets member pagination when switching projects', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        page: 1,
        totalCount: 21,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse({
        page: 2,
        items: [
          {
            userId: 'late-member',
            displayName: 'Late Member',
            userName: 'late-member',
            email: 'late@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-15T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        totalCount: 21,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Second Project',
        description: 'Second project details.',
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'second-owner',
            displayName: 'Second Owner',
            userName: 'second-owner',
            email: 'second@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-20T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
        page: 1,
        totalCount: 1,
        totalPages: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    fireEvent.click(
      within(await screen.findByRole('navigation', { name: /member pagination/i }))
        .getByRole('button', { name: /next/i }),
    )
    expect(await screen.findByText(/late member/i)).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(await screen.findByText(/second owner/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/22222222-2222-2222-2222-222222222222/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id shows the edit action only to project owners', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('link', { name: /edit project/i })).toHaveAttribute(
      'href',
      '/projects/11111111-1111-1111-1111-111111111111/edit',
    )
  })

  it('/projects/:id hides the edit action for inactive owner projects', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(
      await within(await screen.findByLabelText(/project status/i)).findByText(/^inactive$/i),
    ).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /edit project/i })).not.toBeInTheDocument()
  })

  it('/projects/:id lets owners deactivate projects after confirmation and refreshes state', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'active-member',
            displayName: 'Active Member',
            userName: 'active-member',
            email: 'active@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
        version: 2,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'active-member',
            displayName: 'Active Member',
            userName: 'active-member',
            email: 'active@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: '2026-05-12T00:00:00Z',
            isActive: false,
          },
        ],
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    const memberList = await screen.findByRole('list', { name: /project members/i })
    expect(within(memberList).getByText(/active member/i)).toBeInTheDocument()
    expect(within(memberList).getAllByText(/^active$/i).length).toBeGreaterThan(0)

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    expect(screen.getByRole('alertdialog', { name: /deactivate project/i })).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111?version=1',
      expect.objectContaining({ method: 'DELETE' }),
    )

    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))

    expect(
      await within(await screen.findByLabelText(/project status/i)).findByText(/^inactive$/i),
    ).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(/project deactivated/i)
    await waitFor(() => {
      expect(within(screen.getByRole('list', { name: /project members/i })).getByText(/^inactive$/i))
        .toBeInTheDocument()
    })
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111?version=1',
      expect.objectContaining({ method: 'DELETE' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id keeps a successful lifecycle update distinct from a failed refresh', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project refresh unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
        version: 2,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/project deactivated/i)
    expect(screen.getByRole('alert')).toHaveTextContent(
      /project updated\. project refresh unavailable/i,
    )
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /refresh project data/i }))

    expect(await screen.findByText(/^inactive$/i)).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('/projects/:id lets owners reactivate projects after confirmation and refreshes state', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: true,
        version: 2,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    fireEvent.click(await screen.findByRole('button', { name: /reactivate project/i }))
    expect(screen.getByRole('alertdialog', { name: /reactivate project/i })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /^reactivate$/i }))

    expect(
      await within(await screen.findByLabelText(/project status/i)).findByText(/^active$/i),
    ).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(/project reactivated/i)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/reactivate?version=1',
      expect.objectContaining({ method: 'POST' }),
    )
  })

  it('/projects/:id hides lifecycle actions from non-owners', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: false }))
      .mockResolvedValueOnce(projectBoardsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    expect(await screen.findByRole('heading', { name: /launch roadmap/i })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /deactivate project/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /reactivate project/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /transfer ownership/i })).not.toBeInTheDocument()
  })

  it('/projects/:id lets owners transfer ownership by confirming an active member', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'grace-user',
            displayName: 'Grace Hopper',
            email: 'grace@example.com',
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: false,
        owner: {
          userId: 'grace-user',
          displayName: 'Grace Hopper',
          userName: 'grace',
          email: 'grace@example.com',
        },
        version: 2,
      }))
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(await screen.findByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(within(dialog).getByLabelText(/find members/i)).toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('button', { name: /transfer ownership to grace hopper/i }))

    const confirmation = screen.getByRole('alertdialog', { name: /transfer ownership/i })
    expect(confirmation).toHaveTextContent(/transfer launch roadmap to grace hopper/i)
    expect(confirmation).toHaveTextContent(/owner-only controls will move/i)
    expect(confirmation).toHaveTextContent(/ada owner will remain an active member unless this would exceed the active project limit/i)
    fireEvent.click(within(confirmation).getByRole('button', { name: /^transfer$/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/project owner updated/i)
    await waitFor(() => {
      expect(within(screen.getByLabelText(/project owner/i)).getByText(/grace hopper/i))
        .toBeInTheDocument()
    })
    expect(screen.queryByRole('link', { name: /edit project/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /add member/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects/${projectId}/transfer-owner`,
      expect.objectContaining({
        body: JSON.stringify({ newOwnerId: 'grace-user' }),
        method: 'POST',
      }),
    )
  })

  it('/projects/:id lets owners transfer ownership while the project is inactive', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse({
        items: [
          {
            userId: 'owner-user',
            displayName: 'Ada Owner',
            userName: 'ada-owner',
            email: 'ada@example.com',
            projectRole: 'Owner',
            joinedAt: '2026-04-01T00:00:00Z',
            leftAt: null,
            isActive: true,
          },
          {
            userId: 'grace-user',
            displayName: 'Grace Hopper',
            userName: 'grace',
            email: 'grace@example.com',
            projectRole: 'Member',
            joinedAt: '2026-04-03T00:00:00Z',
            leftAt: '2026-05-12T00:00:00Z',
            isActive: false,
          },
        ],
      }))
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'grace-user',
            displayName: 'Grace Hopper',
            email: 'grace@example.com',
          },
        ],
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: false,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
        owner: {
          userId: 'grace-user',
          displayName: 'Grace Hopper',
          userName: 'grace',
          email: 'grace@example.com',
        },
        version: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    expect(await screen.findByRole('button', { name: /reactivate project/i })).toBeInTheDocument()
    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.click(screen.getByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(within(dialog).getByText(/grace hopper/i)).toBeInTheDocument()
    expect(within(dialog).queryByText(/^inactive$/i)).not.toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /transfer ownership to grace hopper/i }))

    const confirmation = screen.getByRole('alertdialog', { name: /transfer ownership/i })
    expect(confirmation).toHaveTextContent(/ada owner will be moved to inactive members because this project is inactive/i)
    fireEvent.click(within(confirmation).getByRole('button', { name: /^transfer$/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/project owner updated/i)
    await waitFor(() => {
      expect(within(screen.getByLabelText(/project owner/i)).getByText(/grace hopper/i))
        .toBeInTheDocument()
    })
    expect(screen.queryByRole('button', { name: /reactivate project/i })).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects/${projectId}/transfer-owner/candidates?page=1&pageSize=5`,
      expect.objectContaining({ method: 'GET' }),
    )
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects/${projectId}/transfer-owner`,
      expect.objectContaining({
        body: JSON.stringify({ newOwnerId: 'grace-user' }),
        method: 'POST',
      }),
    )
  })

  it('/projects/:id paginates ownership transfer candidates', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'grace-user',
            displayName: 'Grace Hopper',
            email: 'grace@example.com',
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 6,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'alan-user',
            displayName: 'Alan Turing',
            email: 'alan@example.com',
          },
        ],
        page: 2,
        pageSize: 5,
        totalCount: 6,
        totalPages: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(await screen.findByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(await within(dialog).findByText(/grace hopper/i)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /^next$/i }))

    expect(await within(dialog).findByText(/alan turing/i)).toBeInTheDocument()
    expect(within(dialog).getByText(/page 2 of 2 - 6 candidates/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects/${projectId}/transfer-owner/candidates?page=2&pageSize=5`,
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id searches ownership transfer candidates server-side', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'grace-user',
            displayName: 'Grace Hopper',
            email: 'grace@example.com',
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 6,
        totalPages: 2,
      }))
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'alan-user',
            displayName: 'Alan Turing',
            email: 'alan@example.com',
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 1,
        totalPages: 1,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.click(await screen.findByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(await within(dialog).findByText(/grace hopper/i)).toBeInTheDocument()

    fireEvent.change(within(dialog).getByLabelText(/find members/i), {
      target: { value: 'Alan' },
    })

    expect(await within(dialog).findByText(/alan turing/i)).toBeInTheDocument()
    expect(within(dialog).queryByText(/no eligible members match/i)).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      `https://localhost:7195/api/projects/${projectId}/transfer-owner/candidates?page=1&pageSize=5&search=Alan`,
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('/projects/:id keeps ownership candidates visible while paginating', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    let resolveNextCandidates!: (response: Response) => void
    const nextCandidatesPromise = new Promise<Response>((resolve) => {
      resolveNextCandidates = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [
          {
            id: 'grace-user',
            displayName: 'Grace Hopper',
            email: 'grace@example.com',
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 6,
        totalPages: 2,
      }))
      .mockReturnValueOnce(nextCandidatesPromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(await screen.findByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(await within(dialog).findByText(/grace hopper/i)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /^next$/i }))

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/transfer-owner/candidates?page=2&pageSize=5`,
        expect.objectContaining({ method: 'GET' }),
      )
    })
    expect(within(dialog).getByText(/grace hopper/i)).toBeInTheDocument()
    expect(within(dialog).queryByText(/finding active users/i)).not.toBeInTheDocument()

    await act(async () => {
      resolveNextCandidates(ownershipCandidatesResponse({
        items: [
          {
            id: 'alan-user',
            displayName: 'Alan Turing',
            email: 'alan@example.com',
          },
        ],
        page: 2,
        pageSize: 5,
        totalCount: 6,
        totalPages: 2,
      }))
      await nextCandidatesPromise
    })

    expect(await within(dialog).findByText(/alan turing/i)).toBeInTheDocument()
  })

  it('/projects/:id hides ownership candidate search when no eligible members exist', async () => {
    const projectId = '11111111-1111-1111-1111-111111111111'
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(ownershipCandidatesResponse({
        items: [],
        page: 1,
        pageSize: 5,
        totalCount: 0,
        totalPages: 0,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute(`/projects/${projectId}`)

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        `https://localhost:7195/api/projects/${projectId}/members?page=1&pageSize=20&status=all`,
        expect.objectContaining({ method: 'GET' }),
      )
    })
    fireEvent.click(await screen.findByRole('button', { name: /transfer ownership/i }))

    const dialog = await screen.findByRole('dialog', { name: /transfer ownership/i })
    expect(await within(dialog).findByText(/no eligible members/i)).toBeInTheDocument()
    expect(within(dialog).queryByLabelText(/find members/i)).not.toBeInTheDocument()
    expect(within(dialog).queryByRole('button', { name: /transfer ownership to/i })).not.toBeInTheDocument()
  })

  it('/projects/:id refreshes project data after lifecycle concurrency conflicts', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project was modified by another user.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Server-side Launch Roadmap',
        isOwner: true,
        version: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111')

    await waitFor(() => {
      expect(fetcher).toHaveBeenCalledWith(
        'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111/members?page=1&pageSize=20&status=all',
        expect.objectContaining({ method: 'GET' }),
      )
    })

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))

    expect(await screen.findByRole('alertdialog', { name: /deactivate project/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent(
      /project was modified by another user/i,
    )

    fireEvent.click(screen.getByRole('button', { name: /refresh project data/i }))

    expect(await screen.findByRole('heading', { name: /server-side launch roadmap/i }))
      .toBeInTheDocument()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('/projects/:id ignores stale lifecycle refreshes after navigating to another project', async () => {
    let resolveLifecycleRefresh!: (response: Response) => void
    const lifecycleRefreshPromise = new Promise<Response>((resolve) => {
      resolveLifecycleRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockReturnValueOnce(lifecycleRefreshPromise)
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Second Project',
        description: 'Second project details.',
        isOwner: true,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))
    expect(await screen.findByRole('status')).toHaveTextContent(/project deactivated/i)
    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('heading', { name: /second project/i })).toBeInTheDocument()

    await act(async () => {
      resolveLifecycleRefresh(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
        version: 2,
      }))
      await lifecycleRefreshPromise
    })

    expect(screen.getByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(
      within(screen.getByLabelText(/project status/i)).queryByText(/^inactive$/i),
    ).not.toBeInTheDocument()
  })

  it('/projects/:id clears an in-flight lifecycle dialog after navigating to another project', async () => {
    let resolveDeactivate!: (response: Response) => void
    const deactivatePromise = new Promise<Response>((resolve) => {
      resolveDeactivate = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockReturnValueOnce(deactivatePromise)
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Second Project',
        description: 'Second project details.',
        isOwner: true,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))
    expect(screen.getByRole('button', { name: /updating/i })).toBeDisabled()

    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()

    await act(async () => {
      resolveDeactivate(new Response(null, { status: 204 }))
      await deactivatePromise
    })

    expect(screen.getByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('/projects/:id ignores stale manual lifecycle refresh failures after navigating away', async () => {
    let resolveRetryRefresh!: (response: Response) => void
    const retryRefreshPromise = new Promise<Response>((resolve) => {
      resolveRetryRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project refresh unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      .mockReturnValueOnce(retryRefreshPromise)
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Second Project',
        description: 'Second project details.',
        isOwner: true,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/project refresh unavailable/i)

    fireEvent.click(screen.getByRole('button', { name: /refresh project data/i }))
    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('heading', { name: /second project/i })).toBeInTheDocument()

    await act(async () => {
      resolveRetryRefresh(
        jsonResponse(
          { error: 'Retry refresh unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      await retryRefreshPromise
    })

    expect(screen.getByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(screen.queryByText(/retry refresh unavailable/i)).not.toBeInTheDocument()
  })

  it('/projects/:id clears stale toast messages after navigating to another project', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        isOwner: true,
        isActive: false,
        deactivatedAt: '2026-05-12T00:00:00Z',
        version: 2,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Second Project',
        description: 'Second project details.',
        isOwner: true,
      }))
      .mockResolvedValueOnce(projectBoardsResponse())
      .mockResolvedValueOnce(projectMembersResponse())
    vi.stubGlobal('fetch', fetcher)

    renderProjectRouteWithChanger(
      '/projects/11111111-1111-1111-1111-111111111111',
      '/projects/22222222-2222-2222-2222-222222222222',
    )

    fireEvent.click(await screen.findByRole('button', { name: /deactivate project/i }))
    fireEvent.click(screen.getByRole('button', { name: /^deactivate$/i }))
    expect(await screen.findByRole('status')).toHaveTextContent(/project deactivated/i)

    fireEvent.click(screen.getByRole('button', { name: /open missing project/i }))

    expect(await screen.findByRole('heading', { name: /second project/i })).toBeInTheDocument()
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it('/projects/:id/edit loads owner-editable project data into the form', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    expect(await screen.findByLabelText(/project name/i)).toHaveValue('Launch Roadmap')
    expect(screen.getByLabelText(/project description/i)).toHaveValue(
      'Coordinate the launch milestones.',
    )
    expect(screen.getByLabelText(/start date/i)).toHaveValue('2026-05-01')
    expect(screen.getByLabelText(/end date/i)).toHaveValue('')
  })

  it('/projects/:id/edit blocks non-owners before exposing the form', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /only the project owner can update project information/i,
    )
    expect(screen.queryByRole('button', { name: /save project/i })).not.toBeInTheDocument()
  })

  it('/projects/:id/edit blocks inactive owner projects before exposing the form', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true, isActive: false }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /inactive projects cannot be edited/i,
    )
    expect(screen.queryByRole('button', { name: /save project/i })).not.toBeInTheDocument()
  })

  it('/projects/:id/edit validates fields before submitting', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: '   ' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: '' },
    })
    fireEvent.change(screen.getByLabelText(/end date/i), {
      target: { value: '2026-04-30' },
    })
    fireEvent.click(screen.getByRole('button', { name: /save project/i }))

    expect(screen.getByText(/project name is required/i)).toBeInTheDocument()
    expect(screen.getByText(/project description is required/i)).toBeInTheDocument()
    expect(screen.getByText(/end date cannot be earlier/i)).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111',
      expect.objectContaining({ method: 'PUT' }),
    )
  })

  it('/projects/:id/edit validates date formats before submitting', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    const startDateInput = await screen.findByLabelText(/start date/i)
    Object.defineProperty(startDateInput, 'value', {
      configurable: true,
      get: () => '2026-02-31',
    })
    fireEvent.change(startDateInput)
    fireEvent.click(screen.getByRole('button', { name: /save project/i }))

    expect(screen.getByText(/start date must be a valid date/i)).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111',
      expect.objectContaining({ method: 'PUT' }),
    )
  })

  it('/projects/:id/edit saves updates and redirects to refreshed project details', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Updated Launch Roadmap',
        description: 'Coordinate the refreshed launch milestones.',
        isOwner: true,
        version: 2,
      }))
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Updated Launch Roadmap',
        description: 'Coordinate the refreshed launch milestones.',
        isOwner: true,
        version: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: '  Updated Launch Roadmap  ' },
    })
    fireEvent.change(screen.getByLabelText(/project description/i), {
      target: { value: '  Coordinate the refreshed launch milestones.  ' },
    })
    fireEvent.change(screen.getByLabelText(/end date/i), {
      target: { value: '2026-05-29' },
    })
    fireEvent.click(screen.getByRole('button', { name: /save project/i }))

    expect(await screen.findByRole('heading', { name: /updated launch roadmap/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(/project updated/i)
    expect(screen.getByText(/coordinate the refreshed launch milestones/i))
      .toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/projects/11111111-1111-1111-1111-111111111111',
      expect.objectContaining({
        body: JSON.stringify({
          name: 'Updated Launch Roadmap',
          description: 'Coordinate the refreshed launch milestones.',
          startDate: new Date(Date.UTC(2026, 4, 1)).toISOString(),
          endDate: new Date(Date.UTC(2026, 4, 29)).toISOString(),
          version: 1,
        }),
        method: 'PUT',
      }),
    )
  })

  it('/projects/:id/edit keeps a successful save distinct from a failed refresh', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project refresh unavailable.' },
          { status: 503, statusText: 'Service Unavailable' },
        ),
      )
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Updated Launch Roadmap',
        isOwner: true,
        version: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: 'Updated Launch Roadmap' },
    })
    fireEvent.click(screen.getByRole('button', { name: /save project/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(
      /project updated/i,
    )
    expect(screen.getByRole('alert')).toHaveTextContent(
      /project refresh unavailable/i,
    )
    expect(screen.getByRole('button', { name: /save project/i })).toBeDisabled()
    expect(screen.getByLabelText(/project name/i)).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: /refresh project data/i }))
    expect(await screen.findByLabelText(/project name/i)).toHaveValue(
      'Updated Launch Roadmap',
    )
    expect(screen.getByRole('button', { name: /save project/i })).toBeEnabled()
    expect(screen.getByRole('heading', { name: /edit project/i })).toBeInTheDocument()
  })

  it('/projects/:id/edit refreshes project data after concurrency conflicts', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(projectDetailsResponse({ isOwner: true }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Project was modified by another user.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockResolvedValueOnce(projectDetailsResponse({
        name: 'Server-side Launch Roadmap',
        isOwner: true,
        version: 2,
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/projects/11111111-1111-1111-1111-111111111111/edit')

    fireEvent.change(await screen.findByLabelText(/project name/i), {
      target: { value: 'My Local Rename' },
    })
    fireEvent.click(screen.getByRole('button', { name: /save project/i }))

    expect(await screen.findByRole('alertdialog', { name: /refresh project data/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('button', { name: /save project/i })).toBeDisabled()
    expect(screen.getByLabelText(/project name/i)).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: /^ok$/i }))

    expect(await screen.findByLabelText(/project name/i)).toHaveValue(
      'Server-side Launch Roadmap',
    )
  })

  it('/profile displays profile details read-only and opens them in the edit modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    expect((await screen.findAllByText('Kanban User')).length).toBeGreaterThan(0)
    expect(screen.getByText('user@example.com')).toBeInTheDocument()
    expect(screen.getByText('kanban-user')).toBeInTheDocument()
    expect(screen.getByText('+15551234567')).toBeInTheDocument()
    expect(screen.queryByLabelText(/display name/i)).not.toBeInTheDocument()

    const editDialog = await openEditProfileModal()

    expect(within(editDialog).getByLabelText(/display name/i)).toHaveValue('Kanban User')
    expect(within(editDialog).queryByLabelText(/email/i)).not.toBeInTheDocument()
    expect(within(editDialog).getByLabelText(/username/i)).toHaveValue('kanban-user')
    expect(within(editDialog).getByLabelText(/phone number/i)).toHaveValue('+15551234567')
    expect(within(editDialog).getByRole('button', { name: /^cancel$/i }))
      .toHaveClass('cancel-button')
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('/profile shows a loading state while the editable profile is loading', async () => {
    let resolveProfile!: (response: Response) => void
    const profilePromise = new Promise<Response>((resolve) => {
      resolveProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Profile unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
      )
      .mockReturnValueOnce(profilePromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    expect(await screen.findByRole('heading', { name: /^profile$/i })).toBeInTheDocument()
    expect(screen.getByText(/loading profile/i)).toBeInTheDocument()

    await act(async () => {
      resolveProfile(profileResponse())
      await profilePromise
    })

    expect((await screen.findAllByText('Kanban User')).length).toBeGreaterThan(0)
  })

  it('/profile uses the authenticated profile instead of staying stuck on a pending page load', async () => {
    let resolvePageProfile!: (response: Response) => void
    const pageProfilePromise = new Promise<Response>((resolve) => {
      resolvePageProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockReturnValueOnce(pageProfilePromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    expect((await screen.findAllByText('Kanban User')).length).toBeGreaterThan(0)
    expect(screen.queryByText(/loading profile/i)).not.toBeInTheDocument()

    await act(async () => {
      resolvePageProfile(profileResponse())
      await pageProfilePromise
    })
  })

  it('/profile displays readable profile load errors', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Profile unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Profile unavailable.' },
          { status: 500, statusText: 'Internal Server Error' },
        ),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /unable to load your profile/i,
    )
    expect(screen.getByRole('button', { name: /try again/i })).toBeInTheDocument()
  })

  it('/profile submits updates and reflects the refreshed profile in the UI', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(profileResponse({
        email: 'updated@example.com',
        userName: 'updated-user',
        displayName: 'Updated User',
        phoneNumber: '+15559876543',
        concurrencyStamp: 'updated-stamp',
        updatedAt: '2026-02-02T00:00:00Z',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/username/i), {
      target: { value: 'updated-user' },
    })
    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Updated User' },
    })
    fireEvent.change(within(editDialog).getByLabelText(/phone number/i), {
      target: { value: '+15559876543' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(/profile updated/i)
    expect(screen.queryByRole('dialog', { name: /edit profile/i })).not.toBeInTheDocument()
    expect(screen.getAllByText(/updated user/i).length).toBeGreaterThan(0)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/me',
      expect.objectContaining({
        body: JSON.stringify({
          userName: 'updated-user',
          displayName: 'Updated User',
          phoneNumber: '+15559876543',
          concurrencyStamp: 'stamp',
        }),
        method: 'PUT',
      }),
    )
  })

  it('/profile reports when there are no changes to save', async () => {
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

    const editDialog = await openEditProfileModal()

    expect(within(editDialog).getByLabelText(/display name/i)).toHaveValue('Kanban User')

    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(
      /no profile changes to save/i,
    )
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('/profile treats API no-change responses as a harmless status', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'No changes detected.' },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: ' Kanban User ' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('status')).toHaveTextContent(
      /no profile changes to save/i,
    )
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/me',
      expect.objectContaining({ method: 'PUT' }),
    )
  })

  it('/profile accepts saved profile responses after access token rotation', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    let resolveSavedProfile!: (response: Response) => void
    const savedProfilePromise = new Promise<Response>((resolve) => {
      resolveSavedProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'older-token',
          expiresAt: new Date(Date.now() + 30_000).toISOString(),
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockReturnValueOnce(savedProfilePromise)
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'rotated-token',
          expiresAt: new Date(Date.now() + 5 * 60_000).toISOString(),
        }),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Saved During Rotation' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000)
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe('rotated-token')
    })

    await act(async () => {
      resolveSavedProfile(profileResponse({
        displayName: 'Saved During Rotation',
        concurrencyStamp: 'rotated-profile-stamp',
      }))
      await savedProfilePromise
    })

    expect(await screen.findByRole('status')).toHaveTextContent(/profile updated/i)
    expect(screen.getAllByText(/saved during rotation/i).length).toBeGreaterThan(0)
    expect(loadAuthSession()?.token).toBe('rotated-token')
  })

  it('/profile displays readable validation errors when updates fail', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          {
            title: 'Validation failed',
            errors: {
              PhoneNumber: ['Invalid phone number.'],
            },
          },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/phone number/i), {
      target: { value: 'bad-phone' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/invalid phone number/i)
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it('/profile displays API error messages when updates fail', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Display name cannot exceed 100 characters.' },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'This display name is too long.' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /display name cannot exceed 100 characters/i,
    )
    expect(screen.queryByText(/unable to update your profile/i)).not.toBeInTheDocument()
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it('/profile cleans parameter prefixes from update API errors', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Parameter "displayName": Display name cannot exceed 100 characters.' },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'This display name is too long.' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /^display name cannot exceed 100 characters\.$/i,
    )
    expect(screen.queryByText(/parameter/i)).not.toBeInTheDocument()
  })

  it('/profile cleans trailing parameter details from update API errors', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          {
            error: "Display name must not exceed 50 characters. (Parameter 'displayName')",
          },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'This display name is too long.' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /^display name must not exceed 50 characters\.$/i,
    )
    expect(screen.queryByText(/parameter/i)).not.toBeInTheDocument()
  })

  it('/profile falls back for update failures without API error messages', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(new Response(null, { status: 500, statusText: 'Internal Server Error' }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Updated User' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /unable to update your profile/i,
    )
    expect(screen.queryByText(/internal server error/i)).not.toBeInTheDocument()
  })

  it('/profile alerts on concurrency conflicts and reloads the latest profile', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'User was modified by another request.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockResolvedValueOnce(profileResponse({
        email: 'latest@example.com',
        displayName: 'Latest User',
        phoneNumber: '+15550000000',
        concurrencyStamp: 'latest-stamp',
        updatedAt: '2026-03-03T00:00:00Z',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Stale Edit' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))

    expect(await screen.findByRole('alertdialog')).toHaveTextContent(
      /your profile was changed elsewhere/i,
    )
    expect(within(editDialog).getByRole('button', { name: /save profile/i })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: /^ok$/i }))

    expect((await screen.findAllByText(/latest user/i)).length).toBeGreaterThan(0)
    expect(screen.getByText(/latest@example.com/i)).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('/profile lets users retry when concurrency refresh stalls', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let resolveProfile!: (response: Response) => void
    const stalledProfile = new Promise<Response>((resolve) => {
      resolveProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'User was modified by another request.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockReturnValueOnce(stalledProfile)
      .mockResolvedValueOnce(profileResponse({
        displayName: 'Recovered User',
        concurrencyStamp: 'recovered-stamp',
      }))
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Stale Edit' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))
    fireEvent.click(await screen.findByRole('button', { name: /^ok$/i }))

    expect(screen.getByRole('button', { name: /refreshing/i })).toBeDisabled()

    await act(async () => {
      await vi.advanceTimersByTimeAsync(10_000)
    })

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /unable to refresh profile data/i,
    )
    fireEvent.click(screen.getByRole('button', { name: /^ok$/i }))

    expect((await screen.findAllByText(/recovered user/i)).length).toBeGreaterThan(0)
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()

    await act(async () => {
      resolveProfile(profileResponse({
        displayName: 'Late Stale User',
        concurrencyStamp: 'late-stale-stamp',
      }))
      await stalledProfile
    })
    expect(screen.getAllByText(/recovered user/i).length).toBeGreaterThan(0)
  })

  it('/profile ignores late profile reload responses after logout', async () => {
    let resolveProfile!: (response: Response) => void
    const profilePromise = new Promise<Response>((resolve) => {
      resolveProfile = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'User was modified by another request.' },
          { status: 409, statusText: 'Conflict' },
        ),
      )
      .mockReturnValueOnce(profilePromise)
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    const editDialog = await openEditProfileModal()

    fireEvent.change(within(editDialog).getByLabelText(/display name/i), {
      target: { value: 'Stale Edit' },
    })
    fireEvent.click(within(editDialog).getByRole('button', { name: /save profile/i }))
    fireEvent.click(await screen.findByRole('button', { name: /^ok$/i }))

    expect(screen.getByRole('button', { name: /refreshing/i })).toBeDisabled()

    fireEvent.click(screen.getByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()

    await act(async () => {
      resolveProfile(profileResponse({
        displayName: 'Late Previous User',
      }))
      await profilePromise
    })

    expect(loadAuthSession()).toBeNull()
    expect(screen.queryByText(/late previous user/i)).not.toBeInTheDocument()
  })

  it('/profile opens change password in a modal from the action rail', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))

    expect(screen.getByRole('dialog', { name: /^change password$/i }))
      .toBeInTheDocument()
    expect(screen.getByRole('button', { name: /^cancel$/i }))
      .toHaveClass('cancel-button')
    expect(screen.queryByText(/manage the credentials/i)).not.toBeInTheDocument()
  })

  it('/profile validates required and matching password fields before submitting from the modal', async () => {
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

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))
    const passwordDialog = screen.getByRole('dialog', { name: /^change password$/i })

    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(screen.getByText(/current password is required/i)).toBeInTheDocument()
    expect(screen.getByText(/new password is required/i)).toBeInTheDocument()
    expect(screen.getByText(/confirm your new password/i)).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/^current password$/i), {
      target: { value: 'CurrentPassword123!' },
    })
    fireEvent.change(screen.getByLabelText(/^new password$/i), {
      target: { value: 'NewPassword123!' },
    })
    fireEvent.change(screen.getByLabelText(/^confirm new password$/i), {
      target: { value: 'DifferentPassword123!' },
    })
    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(screen.getByText(/must match/i)).toBeInTheDocument()
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('/profile displays change-password API validation errors clearly in the modal', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          {
            title: 'Validation failed',
            errors: {
              newPassword: [
                'Password must contain a special character.',
                'Password must contain a digit.',
              ],
            },
          },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))
    const passwordDialog = screen.getByRole('dialog', { name: /^change password$/i })

    fireEvent.change(within(passwordDialog).getByLabelText(/^current password$/i), {
      target: { value: 'CurrentPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^new password$/i), {
      target: { value: 'NewPassword123' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^confirm new password$/i), {
      target: { value: 'NewPassword123' },
    })
    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /password must contain a special character/i,
    )
    expect(screen.getByText(/password must contain a digit/i).tagName)
      .toBe('P')
  })

  it('/profile splits comma-separated change-password API messages into separate lines', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          {
            error: 'Passwords must be at least 8 characters., Passwords must have at least one lowercase.',
          },
          { status: 400, statusText: 'Bad Request' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))
    const passwordDialog = screen.getByRole('dialog', { name: /^change password$/i })

    fireEvent.change(within(passwordDialog).getByLabelText(/^current password$/i), {
      target: { value: 'CurrentPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^new password$/i), {
      target: { value: 'short' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^confirm new password$/i), {
      target: { value: 'short' },
    })
    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(await screen.findByText(/passwords must be at least 8 characters/i))
      .toBeInTheDocument()
    expect(screen.getByText(/passwords must have at least one lowercase/i).tagName)
      .toBe('P')
  })

  it('/reset-password clears the authenticated session and broadcasts sign-out after success', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)
    renderRoute('/reset-password#userId=user&token=valid')
    await waitFor(() => expect(loadAuthSession()).not.toBeNull())
    for (const label of ['New password', 'Confirm password'])
      fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
    expect(await screen.findByRole('status')).toHaveTextContent('Your password has been reset')
    expect(loadAuthSession()).toBeNull()
    expect(window.localStorage.getItem('kanban-core-password-change-sign-out')).not.toBeNull()
    fireEvent.click(screen.getByRole('link', { name: 'Return to sign in' }))
    expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
    expect(fetcher).not.toHaveBeenCalledWith('https://localhost:7195/api/auth/logout', expect.anything())
  })

  it('/reset-password signs out the original session after navigation while reset is pending', async () => {
    let completeReset!: (response: Response) => void
    const pendingReset = new Promise<Response>(resolve => { completeReset = resolve })
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async input => {
      const url = String(input)
      if (url.endsWith('/auth/reset-password')) return pendingReset
      if (url.endsWith('/auth/refresh'))
        return jsonResponse({ token: 'original-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      if (url.includes('/me/dashboard/')) return jsonResponse({}, { status: 503 })
      return profileResponse()
    })
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)
    renderRoute('/reset-password#userId=user&token=valid')
    await waitFor(() => expect(loadAuthSession()?.token).toBe('original-token'))
    for (const label of ['New password', 'Confirm password'])
      fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
    await waitFor(() => expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/reset-password', expect.anything(),
    ))
    fireEvent.click(screen.getByRole('link', { name: 'Return to sign in' }))
    await screen.findByRole('region', { name: 'User Dashboard' })

    await act(async () => { completeReset(new Response(null, { status: 204 })); await pendingReset })

    expect(loadAuthSession()).toBeNull()
    expect(window.localStorage.getItem('kanban-core-password-change-sign-out')).not.toBeNull()
    expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
  })

  it.each(['storage', 'broadcast'] as const)('preserves a newer login when delayed reset sign-out arrives through %s', async transport => {
    const cutoff = getLoginRevision()
    let receiveBroadcast!: (event: MessageEvent) => void
    class TestBroadcastChannel {
      addEventListener(_type: string, handler: (event: MessageEvent) => void) { receiveBroadcast = handler }
      removeEventListener() {}
      close() {}
    }
    vi.stubGlobal('BroadcastChannel', transport === 'broadcast' ? TestBroadcastChannel : undefined)
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async input => {
      if (String(input).endsWith('/auth/refresh')) return jsonResponse({}, { status: 401 })
      if (String(input).endsWith('/auth/login'))
        return jsonResponse({ token: 'new-login-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      return profileResponse()
    })
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/login', '/profile')
    await waitFor(() => expect(fetcher).toHaveBeenCalled())
    fireEvent.change(screen.getByLabelText('Email or username'), { target: { value: 'user@example.com' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'Login123!' } })
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }))
    await screen.findByRole('button', { name: /^change password$/i })
    expect(getLoginRevision()).toBeGreaterThan(cutoff)
    act(() => {
      const message = { throughLoginRevision: cutoff }
      if (transport === 'broadcast') receiveBroadcast(new MessageEvent('message', { data: message }))
      else window.dispatchEvent(new StorageEvent('storage', {
        key: 'kanban-core-password-change-sign-out',
        newValue: JSON.stringify({ message, nonce: 'delayed-reset' }),
      }))
    })
    expect(loadAuthSession()?.token).toBe('new-login-token')
    expect(screen.queryByRole('heading', { name: /sign in to kanbancore/i })).not.toBeInTheDocument()
  })

  it('clears an older session when scoped reset sign-out arrives from another tab', async () => {
    vi.stubGlobal('BroadcastChannel', undefined)
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockImplementation(async input => {
      if (String(input).endsWith('/auth/refresh'))
        return jsonResponse({ token: 'old-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      return profileResponse()
    }))
    renderRoute('/profile')
    await screen.findByRole('button', { name: /^change password$/i })
    act(() => window.dispatchEvent(new StorageEvent('storage', {
      key: 'kanban-core-password-change-sign-out',
      newValue: JSON.stringify({ message: { throughLoginRevision: getLoginRevision() }, nonce: 'reset' }),
    })))
    expect(loadAuthSession()).toBeNull()
    expect(await screen.findByRole('heading', { name: /sign in to kanbancore/i })).toBeInTheDocument()
  })

  it('/reset-password ignores stale success after navigation and a new login', async () => {
    const cutoff = getLoginRevision()
    let completeReset!: (response: Response) => void
    const pendingReset = new Promise<Response>(resolve => { completeReset = resolve })
    const fetcher = vi.fn<typeof fetch>().mockImplementation(async input => {
      const url = String(input)
      if (url.endsWith('/auth/reset-password')) return pendingReset
      if (url.endsWith('/auth/refresh')) return jsonResponse({}, { status: 401 })
      if (url.endsWith('/auth/login'))
        return jsonResponse({ token: 'new-login-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      if (url.includes('/me/dashboard/')) return jsonResponse({}, { status: 503 })
      return profileResponse()
    })
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)
    renderRoute('/reset-password#userId=user&token=valid')
    for (const label of ['New password', 'Confirm password'])
      fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
    await waitFor(() => expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/reset-password', expect.anything(),
    ))
    fireEvent.click(screen.getByRole('link', { name: 'Return to sign in' }))
    await screen.findByRole('heading', { name: /sign in to kanbancore/i })
    fireEvent.change(screen.getByLabelText('Email or username'), { target: { value: 'user@example.com' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'Login123!' } })
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }))
    await waitFor(() => expect(loadAuthSession()?.token).toBe('new-login-token'))

    await act(async () => { completeReset(new Response(null, { status: 204 })); await pendingReset })

    expect(loadAuthSession()?.token).toBe('new-login-token')
    expect(JSON.parse(window.localStorage.getItem('kanban-core-password-change-sign-out')!).message)
      .toEqual({ throughLoginRevision: cutoff })
    expect(screen.queryByRole('heading', { name: /sign in to kanbancore/i })).not.toBeInTheDocument()
  })

  it('/reset-password preserves the authenticated session when the reset fails', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' }))
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid reset token.' }, { status: 400 }))
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)
    renderRoute('/reset-password#userId=user&token=invalid')
    await waitFor(() => expect(loadAuthSession()).not.toBeNull())
    for (const label of ['New password', 'Confirm password'])
      fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid reset token')
    expect(loadAuthSession()).not.toBeNull()
    expect(window.localStorage.getItem('kanban-core-password-change-sign-out')).toBeNull()
  })

  it('/profile signs out immediately after a successful password change', async () => {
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
    vi.stubGlobal('BroadcastChannel', undefined)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))
    const passwordDialog = screen.getByRole('dialog', { name: /^change password$/i })

    fireEvent.change(within(passwordDialog).getByLabelText(/^current password$/i), {
      target: { value: 'CurrentPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^new password$/i), {
      target: { value: 'NewPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^confirm new password$/i), {
      target: { value: 'NewPassword123!' },
    })
    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
    expect(
      window.localStorage.getItem('kanban-core-password-change-sign-out'),
    ).not.toBeNull()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/me/change-password',
      expect.objectContaining({
        body: JSON.stringify({
          currentPassword: 'CurrentPassword123!',
          newPassword: 'NewPassword123!',
        }),
        method: 'POST',
      }),
    )
    expect(fetcher).not.toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/logout',
      expect.anything(),
    )
  })

  it('/profile clears the local session after a password change in another tab', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)

    renderRoute('/profile')

    expect(await screen.findByRole('heading', { name: /profile/i }))
      .toBeInTheDocument()

    act(() => {
      window.dispatchEvent(new StorageEvent('storage', {
        key: 'kanban-core-password-change-sign-out',
        newValue: 'another-tab-password-change',
      }))
    })

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('redirects to login when a protected API request returns 401', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Account is inactive.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /^change password$/i }))
    const passwordDialog = screen.getByRole('dialog', { name: /^change password$/i })

    fireEvent.change(within(passwordDialog).getByLabelText(/^current password$/i), {
      target: { value: 'CurrentPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^new password$/i), {
      target: { value: 'NewPassword123!' },
    })
    fireEvent.change(within(passwordDialog).getByLabelText(/^confirm new password$/i), {
      target: { value: 'NewPassword123!' },
    })
    fireEvent.click(within(passwordDialog).getByRole('button', { name: /update password/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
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

  it('submits login credentials, keeps token in memory, and returns to the requested profile', async () => {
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

    renderRoute('/login', '/profile')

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
      'https://localhost:7195/api/auth/login',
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
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/login', '/profile')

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

    renderRoute('/login', '/profile')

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

    renderRoute('/login', '/profile')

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

    renderRoute('/login', '/profile')

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'kanban-user' },
    })
    fireEvent.change(screen.getByLabelText(/password/i), {
      target: { value: 'wrong-password' },
    })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /unable to sign in with those credentials/i,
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

    renderRoute('/login', '/profile')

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
      'https://localhost:7195/api/auth/refresh',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
    expect(fetcher).toHaveBeenCalledTimes(4)
  })

  it('clears and reloads the profile when refresh changes the token subject', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.setSystemTime(new Date('2026-05-10T00:00:00.000Z'))

    let resolveNextProfile!: (response: Response) => void
    const nextProfilePromise = new Promise<Response>((resolve) => {
      resolveNextProfile = resolve
    })
    const aliceToken = jwtWithClaims({
      sub: 'alice-user',
      exp: Math.floor((Date.now() + 5 * 60_000) / 1000),
    })
    const bobToken = jwtWithClaims({
      sub: 'bob-user',
      exp: Math.floor((Date.now() + 10 * 60_000) / 1000),
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockResolvedValueOnce(jsonResponse({
        token: aliceToken,
        expiresAt: new Date(Date.now() + 5 * 60_000).toISOString(),
      }))
      .mockResolvedValueOnce(profileResponse({
        email: 'alice@example.com',
        userName: 'alice',
        displayName: 'Alice',
      }))
      .mockResolvedValueOnce(jsonResponse({
        token: bobToken,
        expiresAt: new Date(Date.now() + 10 * 60_000).toISOString(),
      }))
      .mockReturnValueOnce(nextProfilePromise)
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/login', '/profile')

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'alice' },
    })
    fireEvent.change(screen.getByLabelText(/password/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    await waitFor(() => {
      expect(loadAuthSession()?.user?.displayName).toBe('Alice')
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(4 * 60_000)
    })

    await waitFor(() => {
      expect(loadAuthSession()?.token).toBe(bobToken)
    })
    expect(loadAuthSession()?.user).toBeNull()

    await act(async () => {
      resolveNextProfile(profileResponse({
        email: 'bob@example.com',
        userName: 'bob',
        displayName: 'Bob',
      }))
      await nextProfilePromise
    })

    await waitFor(() => {
      expect(loadAuthSession()?.user?.displayName).toBe('Bob')
    })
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

    renderRoute('/login', '/profile')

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

    renderRoute('/login', '/profile')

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
      /unable to sign in with those credentials/i,
    )
  })

  it('verifies email before account details and redirects to login without a session', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2099-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/register')
    expect(screen.queryByLabelText(/username/i)).not.toBeInTheDocument()
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.change(await screen.findByLabelText(/verification code/i), { target: { value: '123456' } })
    expect(screen.queryByLabelText(/^password$/i)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /resend available/i })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    fireEvent.change(await screen.findByLabelText(/username/i), { target: { value: 'new-user' } })
    fireEvent.change(screen.getByLabelText(/^password$/i), { target: { value: 'Password123!' } })
    fireEvent.click(screen.getByRole('button', { name: /create account/i }))
    expect(await screen.findByRole('heading', { name: /sign in/i })).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/auth/register', expect.objectContaining({ body: JSON.stringify({ email: 'new@example.com' }), credentials: 'include' }))
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/auth/register/attempt-one/verify', expect.objectContaining({ body: JSON.stringify({ otp: '123456' }), credentials: 'include' }))
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/auth/register/attempt-one/complete', expect.objectContaining({ body: JSON.stringify({ username: 'new-user', password: 'Password123!' }), credentials: 'include' }))
  })

  it.each([
    ['password rules', 400, 'Passwords must have at least one non alphanumeric character.', 'Passwords must have at least one non alphanumeric character.'],
    ['expired registration', 400, 'Invalid or expired registration. Please start again.', 'Invalid or expired registration. Please start again.'],
    ['account conflict', 409, 'Unable to complete registration.', "We couldn't create your account. Try a different username. If you already registered this email, sign in instead."],
    ['rate limit', 429, 'Too many requests. Please try again later.', 'Too many requests. Please try again later.'],
    ['server failure', 500, 'An unexpected error occurred.', "We couldn't create your account right now. Please try again."],
  ] as const)('clarifies account creation errors for %s', async (_scenario, status, apiMessage, expectedMessage) => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2099-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse({ error: apiMessage }, { status })))
    renderRoute('/register')
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.change(await screen.findByLabelText(/verification code/i), { target: { value: '123456' } })
    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    fireEvent.change(await screen.findByLabelText(/username/i), { target: { value: 'new-user' } })
    fireEvent.change(screen.getByLabelText(/^password$/i), { target: { value: 'Password123' } })
    fireEvent.click(screen.getByRole('button', { name: /create account/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(expectedMessage)
    expect(screen.getByLabelText(/username/i)).toHaveValue('new-user')
    expect(screen.getByRole('button', { name: /start again/i })).toBeEnabled()
    expect(loadAuthSession()).toBeNull()
  })

  it('keeps account details hidden when OTP verification fails and allows restarting', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2099-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(jsonResponse({ error: "We couldn't verify your code. Check it and try again. If it still fails, select Start again." }, { status: 400 })))
    renderRoute('/register')
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.change(await screen.findByLabelText(/verification code/i), { target: { value: '000000' } })
    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/couldn't verify your code/i)
    expect(screen.queryByText(/if this email is eligible for registration/i)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /resend available/i })).toBeDisabled()
    expect(screen.queryByLabelText(/^password$/i)).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /start again/i }))
    expect(screen.getByLabelText(/email/i)).toBeInTheDocument()
  })

  it('keeps registration feedback mounted while retrying verification', async () => {
    let finishVerification: ((response: Response) => void) | undefined
    const errorMessage = "We couldn't verify your code. Check it and try again. If it still fails, select Start again."
    vi.stubGlobal('fetch', vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2099-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(jsonResponse({ error: errorMessage }, { status: 400 }))
      .mockImplementationOnce(() => new Promise<Response>(resolve => { finishVerification = resolve })))
    renderRoute('/register')
    fireEvent.change(await screen.findByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.change(await screen.findByLabelText(/verification code/i), { target: { value: '000000' } })
    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    const feedback = await screen.findByRole('alert')

    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    expect(screen.getByRole('alert')).toBe(feedback)
    expect(feedback).toHaveTextContent(errorMessage)
    expect(screen.getByRole('button', { name: /please wait/i })).toBeDisabled()
    await waitFor(() => expect(finishVerification).toBeDefined())
    await act(async () => { finishVerification!(jsonResponse({ error: errorMessage }, { status: 400 })) })

    expect(screen.getByRole('alert')).toBe(feedback)
    expect(screen.getByRole('button', { name: /verify code/i })).toBeEnabled()
  })

  it('resends after a wrong code once the current code has expired', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2000-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(jsonResponse({ error: "We couldn't verify your code. Check it and try again. If it still fails, select Start again." }, { status: 400 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2099-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
    vi.stubGlobal('fetch', fetcher)
    renderRoute('/register')
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.change(await screen.findByLabelText(/verification code/i), { target: { value: '000000' } })
    fireEvent.click(screen.getByRole('button', { name: /verify code/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/couldn't verify your code/i)
    fireEvent.click(screen.getByRole('button', { name: 'Resend code', exact: true }))
    expect(await screen.findByRole('status')).toHaveTextContent(/if this request is eligible, we'll send a new code/i)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByLabelText(/verification code/i)).toHaveValue('')
    expect(screen.getByRole('button', { name: /resend available/i })).toBeDisabled()
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/auth/register/attempt-one/resend', expect.objectContaining({ method: 'POST', credentials: 'include' }))
  })

  it('shows a resend rate limit without retaining the earlier sent notice', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2000-01-01T00:00:00Z', expiresAt: '2099-01-01T00:09:00Z' }))
      .mockResolvedValueOnce(jsonResponse({ error: 'Too many requests. Please try again later.' }, { status: 429 })))
    renderRoute('/register')
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    fireEvent.click(await screen.findByRole('button', { name: 'Resend code', exact: true }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/too many requests/i)
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Resend code', exact: true })).toBeEnabled()
  })

  it('directs expired registrations to start again instead of allowing failed resend requests', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ error: 'Invalid refresh token.' }, { status: 401 }))
      .mockResolvedValueOnce(jsonResponse({ registrationId: 'attempt-one', otpExpiresAt: '2000-01-01T00:00:00Z', expiresAt: '2000-01-01T00:09:00Z' })))
    renderRoute('/register')
    fireEvent.change(screen.getByLabelText(/email/i), { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send verification code/i }))
    expect(await screen.findByRole('status')).toHaveTextContent(/this registration has expired/i)
    expect(screen.getByRole('button', { name: 'Verify code', exact: true })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Resend code', exact: true })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: /start again/i }))
    expect(screen.getByLabelText(/email/i)).toBeInTheDocument()
  })
  it.each(['cancel then confirm', 'clean task', 'session expiry'] as const)('handles %s sign-out while a task editor is open', async scenario => {
    const fetcher = vi.fn<typeof fetch>(async (input) => {
      const url = String(input)
      if (url.endsWith('/auth/refresh')) return jsonResponse({ token: 'refreshed-token', expiresAt: '2099-01-01T00:00:00.000Z' })
      if (url.endsWith('/me')) return profileResponse()
      if (url.endsWith('/workspace-summary')) return boardWorkspaceSummaryResponse({ isActiveMember: true })
      if (url.endsWith('/columns')) return boardColumnsResponse()
      if (url.endsWith('/statuses')) return boardStatusesResponse()
      if (url.includes('/tasks?columnId=column-todo')) return boardTasksResponse()
      if (url.includes('/tasks?')) return boardTasksResponse([])
      if (url.endsWith('/tasks/task-one')) return boardTaskDetailsResponse({ dueDate: '2099-01-01T09:30:00.000Z' })
      if (url.includes('/members?')) return activeProjectMembersResponse()
      if (url.endsWith('/auth/logout')) return new Response(null, { status: 204 })
      return jsonResponse({ error: `Unhandled request: ${url}` }, { status: 500 })
    })
    vi.stubGlobal('fetch', fetcher)
    const boardPath = '/projects/11111111-1111-1111-1111-111111111111/boards/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
    renderRouteWithPathProbe(boardPath)
    fireEvent.click(await screen.findByRole('button', { name: /open draft launch plan details/i }))
    fireEvent.click(await screen.findByRole('button', { name: 'Edit task' }))
    if (scenario !== 'clean task') {
      fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Unsaved sign-out draft' } })
    }
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    confirm.mockClear()

    if (scenario === 'session expiry') {
      await act(async () => { handleUnauthorized('/boards', 'refreshed-token') })
      await screen.findByRole('heading', { name: /sign in to kanbancore/i })
      expect(confirm).not.toHaveBeenCalled()
      expect(loadAuthSession()).toBeNull()
      confirm.mockRestore()
      return
    }

    if (scenario === 'clean task') {
      fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))
      await screen.findByRole('heading', { name: /sign in to kanbancore/i })
      expect(confirm).not.toHaveBeenCalled()
      expect(loadAuthSession()).toBeNull()
      expect(fetcher.mock.calls.some(([url]) => String(url).endsWith('/auth/logout'))).toBe(true)
      confirm.mockRestore()
      return
    }

    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))
    expect(confirm).toHaveBeenCalledTimes(1)
    expect(screen.getByLabelText('Task title')).toHaveValue('Unsaved sign-out draft')
    expect(screen.getByLabelText('Current path')).toHaveTextContent(boardPath)
    expect(loadAuthSession()).not.toBeNull()
    expect(fetcher.mock.calls.some(([url]) => String(url).endsWith('/auth/logout'))).toBe(false)

    confirm.mockReturnValue(true)
    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))
    await screen.findByRole('heading', { name: /sign in to kanbancore/i })
    expect(confirm).toHaveBeenCalledTimes(2)
    expect(loadAuthSession()).toBeNull()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/logout',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
    confirm.mockRestore()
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

    const confirm = vi.spyOn(window, 'confirm')
    confirm.mockClear()
    fireEvent.click(await screen.findByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()
    expect(confirm).not.toHaveBeenCalled()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/logout',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
  })

  it('waits for pending logout cleanup before starting a new login', async () => {
    let resolveLogout!: (response: Response) => void
    const logoutPromise = new Promise<Response>((resolve) => {
      resolveLogout = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
      .mockReturnValueOnce(logoutPromise)
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'new-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/profile')

    fireEvent.click(await screen.findByRole('button', { name: /sign out/i }))
    await screen.findByRole('heading', { name: /sign in to kanbancore/i })

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'kanban-user' },
    })
    fireEvent.change(screen.getByLabelText(/^password$/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }))

    expect(fetcher).toHaveBeenCalledTimes(3)

    resolveLogout(new Response(null, { status: 204 }))

    expect(await screen.findByRole('heading', { name: /^profile$/i }))
      .toBeInTheDocument()
    expect(loadAuthSession()?.token).toBe('new-token')
  })

  it('rejects and cleans up a login superseded by a password change in another tab', async () => {
    let resolveLogin!: (response: Response) => void
    const loginPromise = new Promise<Response>((resolve) => {
      resolveLogin = resolve
    })
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
      .mockReturnValueOnce(loginPromise)
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('BroadcastChannel', undefined)

    renderRoute('/login')

    fireEvent.change(screen.getByLabelText(/email or username/i), {
      target: { value: 'kanban-user' },
    })
    fireEvent.change(screen.getByLabelText(/^password$/i), {
      target: { value: 'Password123!' },
    })
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }))

    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))

    act(() => {
      window.dispatchEvent(new StorageEvent('storage', {
        key: 'kanban-core-password-change-sign-out',
        newValue: 'another-tab-password-change',
      }))
    })

    await act(async () => {
      resolveLogin(jsonResponse({
        token: 'superseded-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      await loginPromise
    })

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /sign-in was canceled because your session changed/i,
    )
    expect(loadAuthSession()).toBeNull()
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/logout',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
  })

  it('ignores late login profile responses after logout', async () => {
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
          token: 'fresh-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockReturnValueOnce(profilePromise)
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(
        jsonResponse(
          { error: 'Invalid refresh token.' },
          { status: 401, statusText: 'Unauthorized' },
        ),
      )
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/login', '/profile')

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
    fireEvent.click(screen.getByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: /sign in to kanbancore/i }),
    ).toBeInTheDocument()
    expect(loadAuthSession()).toBeNull()

    await act(async () => {
      resolveProfile(profileResponse({
        displayName: 'Late Previous User',
      }))
      await profilePromise
    })

    expect(loadAuthSession()).toBeNull()
    expect(screen.queryByText(/late previous user/i)).not.toBeInTheDocument()
  })

  it('unknown routes render the Not Found page', () => {
    renderRoute('/not-a-real-route')

    expect(
      screen.getByRole('heading', { name: /page not found/i }),
    ).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /go to login/i })).toHaveAttribute(
      'href',
      '/login',
    )
  })

  it('unknown routes offer profile navigation after session restore', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({
          token: 'refreshed-token',
          expiresAt: '2099-01-01T00:00:00.000Z',
        }),
      )
      .mockResolvedValueOnce(profileResponse())
    vi.stubGlobal('fetch', fetcher)

    renderRoute('/not-a-real-route')

    expect(
      await screen.findByRole('link', { name: /go to profile/i }),
    ).toHaveAttribute('href', '/profile')
  })

  it('public and authenticated layouts are separated', async () => {
    const login = renderRoute('/login')

    expect(login.container.querySelector('.public-layout')).toBeInTheDocument()
    expect(
      login.container.querySelector('.authenticated-layout'),
    ).not.toBeInTheDocument()

    await waitFor(() => {
      expect(loadAuthSession()).toBeNull()
    })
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
