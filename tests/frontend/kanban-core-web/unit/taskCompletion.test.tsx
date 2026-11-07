import { TestRouter as MemoryRouter } from './TestRouter'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import type { StatusOutcome } from '@app/boards/statusOutcomes'
import { BoardPage } from '@app/routes/pages/BoardPage'

// Keep board workflow tests independent of the separately tested comments reader.
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  createTaskComment: vi.fn(),
  getTaskComments: async () => ({ items: [], nextCursor: null }),
  getTaskCommentRevisions: async () => [],
}))

vi.mock('@app/realtime/useBoardRealtime', () => ({ useBoardRealtime: () => {} }))
afterEach(() => vi.unstubAllGlobals())

it.each(['Cancelled', 'Rejected'] as const)('shows %s as a distinct terminal outcome', async initialOutcome => {
  setup({ initialOutcome })
  const card = await screen.findByRole('article', { name: 'Review release' })
  expect(within(card).getByText(initialOutcome)).toBeInTheDocument()
  expect(within(card).queryByText('Completed')).not.toBeInTheDocument()
  expect(card.querySelector('.is-overdue')).toBeNull()
  expect(card.querySelector(`.is-${initialOutcome.toLowerCase()}`)).not.toBeNull()
  expect(within(screen.getByLabelText('Board state')).getByText('Finished')).toBeInTheDocument()
  fireEvent.click(within(card).getByRole('button'))
  const facts = await screen.findByRole('region', { name: 'Task information' })
  expect(within(facts).getByText(initialOutcome, { selector: 'dd' })).toBeInTheDocument()
  expect(within(facts).getByText('Finished at').nextElementSibling).toHaveTextContent(new Date('2026-10-11T01:00:00Z').toLocaleString())
})

it.each(['Cancelled', 'Rejected'] as const)('refreshes cards and timestamps after a Completed to %s status change', async outcome => {
  const fetcher = setup()
  const card = await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(within(card).getByRole('button'))
  await screen.findByRole('region', { name: 'Task information' })
  fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
  fireEvent.click(within(screen.getByRole('list', { name: 'Task statuses' })).getByRole('button', { name: 'Edit' }))
  fireEvent.change(screen.getByRole('combobox', { name: 'Outcome' }), { target: { value: outcome } })
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }))
  await waitFor(() => expect(fetcher.mock.calls.some(([, init]) => init?.method === 'PUT'
    && JSON.parse(String(init.body)).outcome === outcome)).toBe(true))
  await waitFor(() => expect(within(screen.getByRole('article', { name: 'Review release' })).getByText(outcome)).toBeInTheDocument())
  await waitFor(() => expect(within(screen.getByRole('region', { name: 'Task information' })).getByText('Finished at').nextElementSibling)
    .toHaveTextContent(new Date('2026-10-11T01:00:00Z').toLocaleString()))
  expect(within(screen.getByLabelText('Board state')).getByText('Finished')).toBeInTheDocument()
})

function setup(options: { rejectStatusUpdate?: boolean; rejectTaskUpdate?: boolean; rejectTaskMove?: boolean; failCompletionRefresh?: boolean; inactiveBoard?: boolean; initiallyCompleted?: boolean; initialOutcome?: StatusOutcome } = {}) {
  let outcome: StatusOutcome = options.initialOutcome ?? ((options.initiallyCompleted ?? true) ? 'Completed' : 'None')
  let taskRefreshFailed = false
  const task = () => ({
    id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a', title: 'Review release',
    description: 'Final review', assigneeUserId: null, assigneeDisplayName: null, assigneeUserName: null,
    dueDate: '2020-01-01T00:00:00Z', createdAt: '2020-01-01T00:00:00Z', updatedAt: '2026-10-10T00:00:00Z',
    order: 1, version: outcome === 'Completed' ? 2 : 3, isActive: true, outcome,
    finishedAt: outcome === 'None' ? null : outcome === 'Completed' ? '2026-10-10T01:00:00Z' : '2026-10-11T01:00:00Z',
  })
  const json = (value: unknown) => new Response(JSON.stringify(value), { headers: { 'content-type': 'application/json' } })
  const fetcher = vi.fn<typeof fetch>(async (input, init) => {
    const url = String(input)
    if (options.rejectTaskMove && init?.method === 'PATCH') {
      outcome = 'None'
      return new Response(JSON.stringify({ error: 'Task was modified by another user.' }), {
        status: 409,
        headers: { 'content-type': 'application/json' },
      })
    }
    if (init?.method === 'PUT') {
      if (options.rejectTaskUpdate && url.endsWith('/tasks/task-a')) {
        outcome = 'None'
        return new Response(JSON.stringify({ error: 'Task was modified by another user.' }), {
          status: 409,
          headers: { 'content-type': 'application/json' },
        })
      }
      if (options.rejectStatusUpdate) {
        outcome = 'None'
        return new Response(JSON.stringify({ error: 'Status was modified by another user.' }), {
          status: 409,
          headers: { 'content-type': 'application/json' },
        })
      }
      outcome = JSON.parse(String(init.body)).outcome
      return new Response(null, { status: 204 })
    }
    if (init?.method === 'POST') return json({ id: 'new-status', boardId: 'board-a', name: 'Accepted', version: 1, isActive: true, outcome: 'Completed' })
    if (url.endsWith('/workspace-summary')) return json({
      id: 'board-a', projectId: 'project-a', name: 'Release', isActive: !options.inactiveBoard, isOwner: true,
      isActiveMember: true, isProjectActive: true, status: outcome !== 'None' ? 'Finished' : 'Overdue',
    })
    if (url.endsWith('/columns')) return json([
      { id: 'column-a', boardId: 'board-a', name: 'Tasks', order: 1, version: 1, isActive: true },
      ...(options.rejectTaskMove ? [{ id: 'column-b', boardId: 'board-a', name: 'Review', order: 2, version: 1, isActive: true }] : []),
    ])
    if (url.endsWith('/statuses')) return json([{ id: 'status-a', boardId: 'board-a', name: 'Reviewed', version: 2, isActive: true, outcome }])
    if (url.includes('/tasks?')) {
      if (url.includes('columnId=column-b')) return json([])
      if (options.failCompletionRefresh && outcome === 'None' && !taskRefreshFailed) {
        taskRefreshFailed = true
        return new Response(JSON.stringify({ error: 'Unable to load tasks.' }), {
          status: 500,
          headers: { 'content-type': 'application/json' },
        })
      }
      return json([task()])
    }
    if (url.endsWith('/tasks/task-a')) return json(task())
    return json([])
  })
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
    <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
  </MemoryRouter>)
  return fetcher
}

it.each([false, true])('presents an inactive board before its derived completion/date state (completed: %s)', async initiallyCompleted => {
  setup({ inactiveBoard: true, initiallyCompleted })
  const state = await screen.findByLabelText('Board state')
  expect(within(state).getByText('Inactive')).toBeInTheDocument()
  expect(within(state).queryByText('Completed')).not.toBeInTheDocument()
  expect(within(state).queryByText('Overdue')).not.toBeInTheDocument()
})

it('shows completion before overdue styling and retains due date and completion time in the drawer', async () => {
  setup()
  const card = await screen.findByRole('article', { name: 'Review release' })
  expect(within(card).getByText('Completed')).toBeInTheDocument()
  expect(card.querySelector('.is-overdue')).toBeNull()
  expect(card.querySelector('.is-completed')).not.toBeNull()
  fireEvent.click(within(card).getByRole('button'))
  const facts = await screen.findByRole('region', { name: 'Task information' })
  expect(within(facts).getByText('Due date')).toBeInTheDocument()
  expect(within(facts).getByText('Finished at')).toBeInTheDocument()
  expect(within(facts).getByText(new Date('2026-10-10T01:00:00Z').toLocaleString())).toBeInTheDocument()
  expect(within(facts).getByText('Completed', { selector: 'dd' })).toBeInTheDocument()
})

it('updates completion configuration and immediately restores overdue display without realtime', async () => {
  const fetcher = setup()
  await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
  const list = screen.getByRole('list', { name: 'Task statuses' })
  fireEvent.click(within(list).getByRole('button', { name: 'Edit' }))
  const outcome = screen.getByRole('combobox', { name: 'Outcome' })
  expect(outcome).toHaveValue('Completed')
  fireEvent.change(outcome, { target: { value: 'None' } })
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }))
  await waitFor(() => expect(fetcher.mock.calls.some(([, init]) => init?.method === 'PUT'
    && JSON.parse(String(init.body)).outcome === 'None')).toBe(true))
  await waitFor(() => expect(screen.getByRole('article', { name: 'Review release' }).querySelector('.is-overdue')).not.toBeNull())
  expect(screen.getByText('Overdue')).toBeInTheDocument()
  expect(within(screen.getByRole('article', { name: 'Review release' })).queryByText('Completed')).not.toBeInTheDocument()
  fireEvent.click(within(screen.getByRole('article', { name: 'Review release' })).getByRole('button'))
  const facts = await screen.findByRole('region', { name: 'Task information' })
  expect(within(facts).getByText('Finished at').nextElementSibling).toHaveTextContent('—')
})

it('includes the chosen completion setting when creating a status', async () => {
  const fetcher = setup()
  await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
  fireEvent.click(screen.getByRole('button', { name: 'Add status' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Status name' }), { target: { value: 'Accepted' } })
  fireEvent.change(screen.getByRole('combobox', { name: 'Outcome' }), { target: { value: 'Completed' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create status' }))
  await waitFor(() => expect(fetcher.mock.calls.some(([, init]) => init?.method === 'POST'
    && JSON.parse(String(init.body)).name === 'Accepted' && JSON.parse(String(init.body)).outcome === 'Completed')).toBe(true))
})

it.each([false, true])('refreshes board completion after a task conflict (refresh initially fails: %s)', async (failCompletionRefresh) => {
  setup({ rejectTaskUpdate: true, failCompletionRefresh })
  const card = await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(within(card).getByRole('button'))
  await screen.findByRole('region', { name: 'Task information' })
  fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Task title' }), { target: { value: 'My edited title' } })
  fireEvent.click(screen.getByRole('button', { name: 'Confirm task changes' }))

  await screen.findAllByText('Task was modified by another user.')
  if (failCompletionRefresh) {
    const refresh = await screen.findByRole('button', { name: 'Refresh columns' })
    expect(within(screen.getByRole('article', { name: 'Review release' })).getByText('Completed')).toBeInTheDocument()
    fireEvent.click(refresh)
  }
  await waitFor(() => expect(screen.getByRole('article', { name: 'Review release' }).querySelector('.is-overdue')).not.toBeNull())
  await waitFor(() => expect(screen.getByText('Overdue')).toBeInTheDocument())
})

it('refreshes board completion after a stale drag-and-drop move', async () => {
  const fetcher = setup({ rejectTaskMove: true })
  const card = await screen.findByRole('article', { name: 'Review release' })
  const targetColumn = screen.getByRole('heading', { name: 'Review', exact: true }).closest('section')!
  const dataTransfer = { dropEffect: '', effectAllowed: '', setData: vi.fn() }
  fireEvent.dragStart(card, { dataTransfer })
  fireEvent.dragOver(targetColumn, { dataTransfer })
  fireEvent.drop(targetColumn, { dataTransfer })

  await screen.findByText('Task was modified by another user.')
  await waitFor(() => expect(screen.getByRole('article', { name: 'Review release' }).querySelector('.is-overdue')).not.toBeNull())
  await waitFor(() => expect(screen.getByText('Overdue')).toBeInTheDocument())
  const move = fetcher.mock.calls.find(([, init]) => init?.method === 'PATCH')
  expect(JSON.parse(String(move?.[1]?.body)).version).toBe(2)
})

it.each([false, true])('reconciles completion after a status conflict without losing an open draft (editing: %s)', async (editing) => {
  setup({ rejectStatusUpdate: true })
  const card = await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(within(card).getByRole('button'))
  await screen.findByRole('region', { name: 'Task information' })
  if (editing) {
    fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Task title' }), { target: { value: 'My unsaved title' } })
  }
  fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
  fireEvent.click(within(screen.getByRole('list', { name: 'Task statuses' })).getByRole('button', { name: 'Edit' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Status name' }), { target: { value: 'Renamed status' } })
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }))

  await screen.findAllByText('Status was modified by another user.')
  await waitFor(() => expect(screen.getByRole('article', { name: 'Review release' }).querySelector('.is-overdue')).not.toBeNull())
  expect(screen.getByText('Overdue')).toBeInTheDocument()
  if (editing) {
    expect(screen.getByRole('textbox', { name: 'Task title' })).toHaveValue('My unsaved title')
  } else {
    await waitFor(() => expect(within(screen.getByRole('region', { name: 'Task information' })).getByText('None')).toBeInTheDocument())
  }
})

it('requires a retry when completion refresh fails during status conflict recovery', async () => {
  setup({ rejectStatusUpdate: true, failCompletionRefresh: true })
  await screen.findByRole('article', { name: 'Review release' })
  fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
  fireEvent.click(within(screen.getByRole('list', { name: 'Task statuses' })).getByRole('button', { name: 'Edit' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Status name' }), { target: { value: 'Renamed status' } })
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }))

  const refresh = await screen.findByRole('button', { name: 'Refresh statuses' })
  expect(screen.getByRole('button', { name: 'Update status' })).toBeDisabled()
  expect(within(screen.getByRole('article', { name: 'Review release' })).getByText('Completed')).toBeInTheDocument()
  fireEvent.click(refresh)

  await waitFor(() => expect(screen.getByRole('article', { name: 'Review release' }).querySelector('.is-overdue')).not.toBeNull())
  expect(screen.getByText('Overdue')).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('button', { name: 'Update status' })).toBeEnabled())
})
