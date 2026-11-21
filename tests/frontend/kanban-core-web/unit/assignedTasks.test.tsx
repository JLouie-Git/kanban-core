import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { UserDashboardPage } from '@app/routes/pages/UserDashboardPage'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { AssignedTaskPreview } from '@app/routes/pages/userDashboardApi'
import { TestRouter } from './TestRouter'

vi.mock('@app/auth/useAuth', () => ({ useAuth: () => ({ status: 'authenticated', session: { token: 'test' } }) }))
vi.mock('@app/realtime/useBoardRealtime', () => ({ useBoardRealtime: () => {} }))
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  getTaskComments: async () => ({ items: [], nextCursor: null }),
  getTaskCommentRevisions: async () => [],
}))

afterEach(() => vi.unstubAllGlobals())

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}

function preview(overrides: Partial<AssignedTaskPreview> = {}): AssignedTaskPreview {
  return {
    taskId: 'task-1', projectId: 'project-1', boardId: 'board-1', statusId: 'status-1',
    title: 'Review release', projectName: 'Product launch', boardName: 'Release board',
    statusName: 'In progress', outcome: 'None', dueDate: '2020-01-01T00:00:00Z',
    updatedAt: '2026-10-01T00:00:00Z', ...overrides,
  }
}

const task = {
  id: 'task-1', boardId: 'board-1', columnId: 'column-1', statusId: 'status-1', title: 'Review release',
  description: 'Check the release', assigneeUserId: null, dueDate: '2020-01-01T00:00:00Z',
  createdAt: '2020-01-01T00:00:00Z', updatedAt: '2026-10-01T00:00:00Z',
  order: 1, version: 1, isActive: true, outcome: 'None', finishedAt: null,
}

function setup(options: {
  tasks?: AssignedTaskPreview[]
  loadPreview?: (outcome: string) => Promise<Response>
  detailStatus?: number
  workspaceStatus?: () => number
} = {}) {
  const fetcher = vi.fn<typeof fetch>(async input => {
    const url = new URL(String(input))
    if (url.pathname.endsWith('/dashboard/tasks/completion-history')) return json({ range: 'CurrentYear', periods: [{ periodStart: '2026-01-01', count: 0 }] })
    if (url.pathname.endsWith('/dashboard/projects/lookup') || url.pathname === '/api/projects') return json({ items: [], page: 1, totalPages: 0, totalCount: 0 })
    if (url.pathname.endsWith('/dashboard/statistics')) return json({ totalProjects: 1, ownedProjects: 1, assignedTasks: 12, completedTasks: 3 })
    if (url.pathname.endsWith('/dashboard/projects')) return json([])
    if (url.pathname.endsWith('/dashboard/tasks')) return options.loadPreview
      ? options.loadPreview(url.searchParams.get('outcome')!) : json(options.tasks ?? [preview()])
    if (url.pathname.endsWith('/workspace-summary') && options.workspaceStatus) {
      const status = options.workspaceStatus()
      if (status === 0) throw new Error('Network unavailable')
      if (status !== 200) return json({}, status)
    }
    if (url.pathname.endsWith('/workspace-summary')) return json({
      id: 'board-1', projectId: 'project-1', name: 'Release board', isActive: true,
      isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Overdue',
    })
    if (url.pathname.endsWith('/columns')) return json([{ id: 'column-1', boardId: 'board-1', name: 'Tasks', order: 1, version: 1, isActive: true }])
    if (url.pathname.endsWith('/statuses')) return json([{ id: 'status-1', name: 'In progress', version: 1, isActive: true, outcome: 'None' }])
    if (url.pathname.endsWith('/tasks')) return json([task])
    if (url.pathname.includes('/tasks/')) return options.detailStatus
      ? json({ message: 'Private server details' }, options.detailStatus) : json(task)
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', fetcher)
  return fetcher
}

function NavigationProbe() {
  const location = useLocation()
  const navigate = useNavigate()
  return <>
    <output aria-label="Current path">{location.pathname + location.search}</output>
    <button onClick={() => navigate(-1)}>Go back</button>
    <button onClick={() => navigate(1)}>Go forward</button>
    <button onClick={() => navigate('/projects/project-1/boards/board-1?taskId=task-1')}>Open task link</button>
  </>
}

function renderPage(path = '/dashboard') {
  return render(<TestRouter initialEntries={[path]}>
    <NavigationProbe />
    <Routes>
      <Route path="/dashboard" element={<UserDashboardPage />} />
      <Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} />
    </Routes>
  </TestRouter>)
}

it('renders at most ten tasks in server order with their metadata and focusable rows', async () => {
  const tasks = Array.from({ length: 12 }, (_, index) => preview({ taskId: `task-${12 - index}`, title: `Task ${12 - index}` }))
  setup({ tasks })
  renderPage()
  const table = await screen.findByRole('table', { name: 'Assigned task preview' })
  const rows = within(table).getAllByRole('row').slice(1)
  expect(rows).toHaveLength(10)
  expect(rows.map(row => within(row).getAllByRole('cell')[0].textContent)).toEqual(tasks.slice(0, 10).map(item => item.title))
  expect(within(rows[0]).getByText('Product launch')).toBeVisible()
  expect(within(rows[0]).getByText('Release board')).toBeVisible()
  expect(within(rows[0]).getByText('In progress')).toBeVisible()
  const row = within(table).getByRole('row', { name: 'View task Task 12' })
  expect(within(table).queryByRole('link')).not.toBeInTheDocument()
  expect(within(table).queryByRole('columnheader', { name: 'Action' })).not.toBeInTheDocument()
  row.focus()
  expect(row).toHaveFocus()
  expect(row.tabIndex).toBe(0)
})

it.each(['Enter', ' '])('opens the task drawer from a focused row with %s', async key => {
  setup()
  renderPage()
  const row = await screen.findByRole('row', { name: 'View task Review release' })
  row.focus()
  expect(row).toHaveFocus()
  fireEvent.keyDown(row, { key })
  expect(await screen.findByRole('dialog', { name: 'Review release' })).toBeVisible()
  expect(screen.getByLabelText('Current path')).toHaveTextContent('/projects/project-1/boards/board-1?taskId=task-1')
})

it('requests all five filters independently and shows empty results', async () => {
  const fetcher = setup({ tasks: [] })
  renderPage()
  await screen.findByText('No assigned tasks match this filter.')
  const filter = screen.getByRole('combobox', { name: 'Task outcome' })
  expect(filter).toHaveValue('unfinished')
  filter.focus()
  for (const outcome of ['completed', 'cancelled', 'rejected', 'all', 'unfinished']) {
    fireEvent.change(filter, { target: { value: outcome } })
    await waitFor(() => expect(screen.queryByText('Loading assigned tasks')).not.toBeInTheDocument())
    expect(filter).toHaveFocus()
    expect(screen.getByText('No assigned tasks match this filter.')).toBeVisible()
  }
  const urls = fetcher.mock.calls.map(([input]) => new URL(String(input)))
  expect(urls.filter(url => url.pathname.endsWith('/dashboard/tasks')).map(url => url.searchParams.get('outcome')))
    .toEqual(['unfinished', 'completed', 'cancelled', 'rejected', 'all', 'unfinished'])
  expect(urls.filter(url => url.pathname.endsWith('/statistics'))).toHaveLength(1)
  expect(urls.filter(url => url.pathname.endsWith('/dashboard/projects'))).toHaveLength(1)
})

it('keeps controls and focus while hiding previous-filter rows through loading, failure, and retry', async () => {
  const pending = Promise.withResolvers<Response>()
  const retry = Promise.withResolvers<Response>()
  let completedRequests = 0
  setup({ loadPreview: async outcome => outcome === 'unfinished' ? json([preview()])
    : ++completedRequests === 1 ? pending.promise : retry.promise })
  renderPage()
  const row = await screen.findByRole('row', { name: 'View task Review release' })
  const filter = screen.getByRole('combobox', { name: 'Task outcome' })
  expect(screen.queryByTitle('Loading assigned tasks')).not.toBeInTheDocument()
  filter.focus()
  fireEvent.change(filter, { target: { value: 'completed' } })
  expect(row).not.toBeInTheDocument()
  expect(document.querySelector('.assigned-tasks-placeholder')).toBeInTheDocument()
  expect(filter).toHaveFocus()
  expect(screen.getByTitle('Loading assigned tasks')).toBeVisible()
  expect(screen.queryByText(/^Showing .* tasks/)).not.toBeInTheDocument()
  expect(within(screen.getByRole('region', { name: 'My Assigned Tasks' })).getByRole('status')).toHaveTextContent('Loading assigned tasks')
  await act(async () => pending.resolve(json({}, 500)))
  expect(await screen.findByRole('alert')).toHaveTextContent('Unable to load assigned tasks')
  expect(screen.queryByTitle('Loading assigned tasks')).not.toBeInTheDocument()
  expect(screen.queryByRole('row', { name: 'View task Review release' })).not.toBeInTheDocument()
  const retryButton = screen.getByRole('button', { name: 'Try again' })
  retryButton.focus()
  fireEvent.click(retryButton)
  expect(screen.getByRole('heading', { name: 'My Assigned Tasks' })).toHaveFocus()
  expect(row).not.toBeInTheDocument()
  expect(screen.getByTitle('Loading assigned tasks')).toBeVisible()
  await act(async () => retry.resolve(json([preview({ taskId: 'task-2', title: 'Completed review', outcome: 'Completed' })])))
  expect(await screen.findByRole('row', { name: 'View task Completed review' })).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(screen.queryByTitle('Loading assigned tasks')).not.toBeInTheDocument()
})

it('does not show an old empty result as the result of a pending filter', async () => {
  const pending = Promise.withResolvers<Response>()
  setup({ loadPreview: async outcome => outcome === 'unfinished' ? json([]) : pending.promise })
  renderPage()
  const empty = await screen.findByText('No assigned tasks match this filter.')
  fireEvent.change(screen.getByRole('combobox', { name: 'Task outcome' }), { target: { value: 'completed' } })
  expect(empty).not.toBeInTheDocument()
  expect(screen.getByTitle('Loading assigned tasks')).toBeVisible()
  await act(async () => pending.resolve(json([])))
  expect(screen.queryByTitle('Loading assigned tasks')).not.toBeInTheDocument()
  expect(screen.getByText('No assigned tasks match this filter.')).toBeVisible()
})

it.each([false, true])('ignores superseded task responses and errors after rapid filters (failure: %s)', async staleFailure => {
  const stale = Promise.withResolvers<Response>()
  const latest = Promise.withResolvers<Response>()
  const fetcher = setup({ loadPreview: async outcome => {
    if (outcome === 'completed') return stale.promise
    if (outcome === 'cancelled') return latest.promise
    return json([preview()])
  } })
  renderPage()
  await screen.findByRole('row', { name: 'View task Review release' })
  const filter = screen.getByRole('combobox', { name: 'Task outcome' })
  fireEvent.change(filter, { target: { value: 'completed' } })
  await waitFor(() => expect(fetcher.mock.calls.some(([url]) => String(url).endsWith('outcome=completed'))).toBe(true))
  fireEvent.change(filter, { target: { value: 'cancelled' } })
  await waitFor(() => expect(fetcher.mock.calls.some(([url]) => String(url).endsWith('outcome=cancelled'))).toBe(true))
  await act(async () => latest.resolve(json([preview({ title: 'Cancelled review', outcome: 'Cancelled' })])))
  await act(async () => stale.resolve(staleFailure ? json({ message: 'Private server details' }, 500) : json([preview({ title: 'Stale review' })])))
  expect(screen.getByRole('row', { name: 'View task Cancelled review' })).toBeVisible()
  expect(screen.queryByText('Stale review')).not.toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(filter).toHaveValue('cancelled')
  expect(fetcher.mock.calls.filter(([url]) => String(url).includes('/dashboard/tasks?'))).toHaveLength(3)
})

it('marks only unfinished tasks due before today UTC as overdue, including a text indication', async () => {
  const today = new Date().toISOString().slice(0, 10)
  setup({ tasks: [
    preview(), preview({ taskId: 'today', dueDate: `${today}T00:00:00Z` }),
    preview({ taskId: 'future', dueDate: '2099-01-01T00:00:00Z' }), preview({ taskId: 'missing', dueDate: null }),
    ...(['Completed', 'Cancelled', 'Rejected'] as const).map(outcome => preview({ taskId: outcome, outcome })),
  ] })
  renderPage()
  const table = await screen.findByRole('table', { name: 'Assigned task preview' })
  expect(within(table).getAllByText('(Overdue)')).toHaveLength(1)
  expect(within(table).getByText('(Overdue)').parentElement).toHaveClass('assigned-task-overdue')
  expect(within(table).getByText('Not set')).toBeVisible()
  expect(within(table).getAllByRole('row')[1]).toHaveTextContent(new Date('2020-01-01T00:00:00Z').toLocaleDateString(undefined, { timeZone: 'UTC' }))
})

it('navigates from the dashboard to the authorized drawer and closes without reloading the board', async () => {
  const fetcher = setup()
  renderPage()
  fireEvent.click(await screen.findByRole('row', { name: 'View task Review release' }))
  const drawer = await screen.findByRole('dialog', { name: 'Review release' })
  await screen.findByRole('article', { name: 'Review release' })
  expect(screen.getByLabelText('Current path')).toHaveTextContent('/projects/project-1/boards/board-1?taskId=task-1')
  const requestCount = fetcher.mock.calls.length
  fireEvent.click(within(drawer).getByRole('button', { name: 'Close task details' }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects\/project-1\/boards\/board-1$/)
  expect(fetcher).toHaveBeenCalledTimes(requestCount)
  fireEvent.click(within(screen.getByRole('article', { name: 'Review release' })).getByRole('button'))
  expect(await screen.findByRole('dialog', { name: 'Review release' })).toBeVisible()
  expect(fetcher.mock.calls.filter(([input]) => String(input).endsWith('/workspace-summary'))).toHaveLength(1)
})

it('restores the drawer on fresh navigation and refresh, preserving other query parameters on close', async () => {
  setup()
  const path = '/projects/project-1/boards/board-1?view=compact&taskId=task-1'
  const page = renderPage(path)
  await screen.findByRole('dialog', { name: 'Review release' })
  page.unmount()
  renderPage(path)
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Review release' })).getByRole('button', { name: 'Close task details' }))
  expect(screen.getByLabelText('Current path')).toHaveTextContent('/projects/project-1/boards/board-1?view=compact')
})

it('responds to query changes and browser history without reloading the workspace', async () => {
  const fetcher = setup()
  renderPage('/projects/project-1/boards/board-1')
  await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(screen.getByRole('button', { name: 'Open task link' }))
  await screen.findByRole('dialog', { name: 'Review release' })
  fireEvent.click(screen.getByRole('button', { name: 'Go back' }))
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  fireEvent.click(screen.getByRole('button', { name: 'Go forward' }))
  expect(await screen.findByRole('dialog', { name: 'Review release' })).toBeVisible()
  expect(screen.getByLabelText('Current path')).toHaveTextContent('?taskId=task-1')
  expect(fetcher.mock.calls.filter(([input]) => String(input).endsWith('/workspace-summary'))).toHaveLength(1)
})

it.each([
  [400, 'This task link is invalid.'], [403, 'You do not have permission to view this task.'],
  [404, 'This task could not be found.'],
])('safely handles a task details HTTP %s and leaves the board usable', async (detailStatus, message) => {
  setup({ detailStatus })
  renderPage('/projects/project-1/boards/board-1?taskId=unavailable')
  const drawer = await screen.findByRole('dialog', { name: 'Task unavailable' })
  expect(within(drawer).getByRole('alert')).toHaveTextContent(message)
  expect(screen.queryByText('Private server details')).not.toBeInTheDocument()
  fireEvent.click(within(drawer).getByRole('button', { name: 'Close task details' }))
  expect(await screen.findByRole('article', { name: 'Review release' })).toBeVisible()
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
})

it('shows an invalid-link notification for an empty task parameter while retaining the board', async () => {
  const fetcher = setup()
  renderPage('/projects/project-1/boards/board-1?taskId=')
  expect(await screen.findByRole('article', { name: 'Review release' })).toBeVisible()
  expect(screen.getByRole('alert')).toHaveTextContent('This task link is invalid.')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(fetcher.mock.calls.some(([input]) => String(input).includes('/tasks/'))).toBe(false)
})

it('encodes query-supplied task IDs as one task-details path segment', async () => {
  const fetcher = setup({ detailStatus: 400 })
  renderPage('/projects/project-1/boards/board-1?taskId=other%2Ftask%3Fsecret%3Dvalue')
  await screen.findByRole('dialog', { name: 'Task unavailable' })
  expect(fetcher.mock.calls.some(([input]) => String(input).endsWith('/tasks/other%2Ftask%3Fsecret%3Dvalue'))).toBe(true)
})

it.each([503, 408, 429, 0])('restores the requested task after retrying an initial workspace failure (%s)', async status => {
  let workspaceFails = true
  setup({ workspaceStatus: () => workspaceFails ? status : 200 })
  renderPage('/projects/project-1/boards/board-1?taskId=task-1')
  await screen.findByRole('heading', { name: 'Board unavailable' })
  expect(screen.getByLabelText('Current path')).toHaveTextContent('taskId=task-1')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  workspaceFails = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByRole('dialog', { name: 'Review release' })).toBeVisible()
  expect(await screen.findByRole('article', { name: 'Review release' })).toBeVisible()
  expect(screen.getByLabelText('Current path')).toHaveTextContent('taskId=task-1')
})

it.each([403, 404])('clears the requested task when workspace access is denied (%s)', async status => {
  setup({ workspaceStatus: () => status })
  renderPage('/projects/project-1/boards/board-1?taskId=task-1')
  await screen.findByRole('heading', { name: 'Board unavailable' })
  await waitFor(() => expect(screen.getByLabelText('Current path')).not.toHaveTextContent('taskId='))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
})
