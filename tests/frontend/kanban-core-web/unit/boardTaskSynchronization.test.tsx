import { TestRouter as MemoryRouter } from './TestRouter'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { Route, Routes, useNavigate } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'
import { createTaskComment, getTaskComments } from '@app/boards/taskCommentsApi'

const realtime = vi.hoisted(() => ({ listener: (_event: BoardInvalidation) => {} }))
// Keep board workflow tests independent of the separately tested comments reader.
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  createTaskComment: vi.fn(),
  getTaskComments: vi.fn(async () => ({ items: [], nextCursor: null })),
  getTaskCommentRevisions: async () => [],
}))

vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string, listener: (event: BoardInvalidation) => void) => { realtime.listener = listener },
}))

afterEach(() => {
  vi.unstubAllGlobals()
  vi.mocked(createTaskComment).mockReset()
  vi.mocked(getTaskComments).mockClear()
})

describe('board task synchronization through REST', () => {
  it('isolates comment hints by project, board, and viewed task without task-edit conflicts', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    const hint = (projectId = 'project-a', boardId = 'board-a', taskId = 'task-a') => act(() => realtime.listener({
      reason: 'comments-change', notification: { projectId, boardId, taskId, reason: 'updated' },
    }))
    hint()
    expect(getTaskComments).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: /Open Original task details/ }))
    await screen.findByLabelText('Add a comment')
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(1))
    const input = screen.getByLabelText('Add a comment')
    fireEvent.change(input, { target: { value: 'Unsent draft' } })
    const requests = context.fetcher.mock.calls.length
    hint('other-project')
    hint('project-a', 'other-board')
    hint('project-a', 'board-a', 'other-task')
    await act(async () => {})
    expect(getTaskComments).toHaveBeenCalledTimes(1)
    hint()
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    expect(context.fetcher).toHaveBeenCalledTimes(requests)
    expect(input).toHaveValue('Unsent draft')
    fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
    fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Task draft' } })
    await act(async () => {})
    const editRequests = context.fetcher.mock.calls.length
    hint()
    await act(async () => {})
    expect(screen.getByLabelText('Task title')).toHaveValue('Task draft')
    expect(screen.queryByText(/Task changed in another session/)).not.toBeInTheDocument()
    expect(context.fetcher).toHaveBeenCalledTimes(editRequests)
  })

  it('refreshes comments through REST on reconnect while retaining a new comment draft', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    fireEvent.click(screen.getByRole('button', { name: /Open Original task details/ }))
    const input = await screen.findByLabelText('Add a comment')
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(1))
    fireEvent.change(input, { target: { value: 'Draft across reconnect' } })
    act(() => realtime.listener({ reason: 'reconnected', boardId: 'board-a' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    expect(input).toHaveValue('Draft across reconnect')
  })

  it('reconciles once after reconnecting during a pending task drop', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishMutation: (response: Response) => void = () => {}
    context.state.mutationResponse = new Promise<Response>(resolve => { finishMutation = resolve })
    const source = screen.getByRole('article', { name: 'Original task' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    fireEvent.drop(screen.getByRole('region', { name: 'Target column' }), { dataTransfer: context.dataTransfer })
    await waitFor(() => expect(context.fetcher.mock.calls.some(([, init]) => init?.method === 'PATCH')).toBe(true))
    act(() => realtime.listener({ reason: 'reconnected', boardId: 'board-a' }))
    fireEvent.dragEnd(source, { dataTransfer: context.dataTransfer })
    expect(context.state.summaryRequests).toBe(1)
    context.state.changed = true
    context.state.statusName = 'Latest status'
    context.state.boardStatus = 'Overdue'
    await act(async () => finishMutation(new Response(null, { status: 204 })))
    await screen.findByRole('article', { name: 'Latest task' })
    expect(screen.getByText('Latest status')).toBeInTheDocument()
    expect(screen.getAllByText('Overdue').length).toBeGreaterThan(0)
    expect(context.state.summaryRequests).toBe(2)
    expect(context.state.columnRequests).toBe(2)
  })

  it.each(['success', 'failure'])('reconciles the complete workspace when a column mutation supersedes a reconnect read ending in %s', async outcome => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    context.state.pendingColumns = new Promise<Response>((resolve, reject) => {
      finishOlder = resolve
      failOlder = reject
    })
    context.state.changed = true
    context.state.statusName = 'Latest status'
    context.state.boardStatus = 'Overdue'
    act(() => realtime.listener({ reason: 'reconnected', boardId: 'board-a' }))
    await waitFor(() => expect(context.state.columnRequests).toBe(2))
    fireEvent.click(screen.getByRole('button', { name: 'More actions for Original column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    await screen.findByText('Column deactivated.')
    await act(async () => {
      if (outcome === 'failure') failOlder(new Error('Obsolete reconnect read failed'))
      else finishOlder(context.json([]))
    })
    expect(screen.getByRole('article', { name: 'Latest task' })).toBeInTheDocument()
    expect(screen.getByText('Latest status')).toBeInTheDocument()
    expect(screen.getAllByText('Overdue').length).toBeGreaterThan(0)
    expect(context.state.summaryRequests).toBe(3)
    expect(context.state.columnRequests).toBe(3)
    expect(context.fetcher.mock.calls.filter(([url]) => String(url).endsWith('/statuses'))).toHaveLength(3)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it.each(['success', 'failure'])('discards a Board A refresh completing with %s after navigation to Board B', async outcome => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    context.state.pendingColumns = new Promise<Response>((resolve, reject) => {
      finishOlder = resolve
      failOlder = reject
    })
    const oldListener = realtime.listener
    act(() => oldListener({ reason: 'reconnected', boardId: 'board-a' }))
    await waitFor(() => expect(context.state.columnRequests).toBe(2))
    fireEvent.click(screen.getByRole('button', { name: 'Switch board' }))
    await context.ready()
    await act(async () => {
      if (outcome === 'failure') failOlder(new Error('Old board unavailable'))
      else finishOlder(context.json([{ id: 'obsolete', boardId: 'board-a', name: 'Obsolete column', order: 1 }]))
      oldListener({ reason: 'subscription-unavailable', boardId: 'board-a' })
      realtime.listener({ reason: 'reconnected', boardId: 'board-a' })
      realtime.listener({ reason: 'tasks-change', notification: {
        projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason: 'updated',
      } })
    })
    expect(context.state.summaryRequests).toBe(3)
    expect(screen.getByRole('article', { name: 'Original task' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Obsolete column' })).not.toBeInTheDocument()
    expect(screen.queryByText('Board unavailable')).not.toBeInTheDocument()
    context.state.changed = true
    act(() => realtime.listener({ reason: 'reconnected', boardId: 'board-b' }))
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(4)
  })

  it('persists a task move through REST while no realtime hints are available', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    context.state.changed = true
    fireEvent.dragStart(screen.getByRole('article', { name: 'Original task' }), { dataTransfer: context.dataTransfer })
    fireEvent.drop(screen.getByRole('region', { name: 'Target column' }), { dataTransfer: context.dataTransfer })
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-a/tasks/task-a/position',
      expect.objectContaining({ method: 'PATCH' }),
    )
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('combines rapid workflow hints into one REST workspace refresh', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    context.state.changed = true
    for (const reason of ['moved', 'updated', 'moved', 'moved']) {
      act(() => realtime.listener({ reason: 'tasks-change', notification: {
        projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason,
      } }))
    }
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(2)
    expect(context.state.columnRequests).toBe(2)
  })

  it.each(['success', 'failure'])('rejects an older workflow refresh finishing with %s after the latest state', async outcome => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    context.state.pendingColumns = new Promise<Response>((resolve, reject) => {
      finishOlder = resolve
      failOlder = reject
    })
    context.notify()
    await waitFor(() => expect(context.state.columnRequests).toBe(2))
    context.state.changed = true
    context.notify()
    await screen.findByRole('article', { name: 'Latest task' })
    await act(async () => {
      if (outcome === 'failure') failOlder(new Error('Old workflow read failed'))
      else finishOlder(context.json([{ id: 'column-a', boardId: 'board-a', name: 'Obsolete column', order: 1, version: 1, isActive: true }]))
    })
    expect(screen.getByRole('article', { name: 'Latest task' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Obsolete column' })).not.toBeInTheDocument()
    expect(screen.queryByText('This board could not be loaded.')).not.toBeInTheDocument()
    expect(context.state.summaryRequests).toBe(3)
  })

  it('cancels a consolidated workflow refresh when navigation changes the board', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    context.notify()
    fireEvent.click(screen.getByRole('button', { name: 'Switch board' }))
    await context.ready()
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 80)) })
    expect(context.state.summaryRequests).toBe(2)
  })

  it('invalidates an old read as soon as a hint arrives, before the consolidated refresh starts', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishOlder: (response: Response) => void = () => {}
    context.state.pendingColumns = new Promise<Response>(resolve => { finishOlder = resolve })
    context.notify()
    await waitFor(() => expect(context.state.columnRequests).toBe(2))
    vi.useFakeTimers()
    try {
      context.state.changed = true
      context.notify()
      await act(async () => finishOlder(context.json([
        { id: 'column-a', boardId: 'board-a', name: 'Obsolete column', order: 1, version: 1, isActive: true },
      ])))
      expect(context.state.summaryRequests).toBe(2)
      expect(screen.getByRole('article', { name: 'Original task' })).toBeInTheDocument()
      expect(screen.queryByRole('region', { name: 'Obsolete column' })).not.toBeInTheDocument()
      await act(async () => { await vi.advanceTimersByTimeAsync(50) })
      expect(screen.getByRole('article', { name: 'Latest task' })).toBeInTheDocument()
      expect(context.state.summaryRequests).toBe(3)
    } finally {
      vi.useRealTimers()
    }
  })

  it('holds a consolidated workflow refresh when a drag starts within its window', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    context.notify()
    const source = screen.getByRole('article', { name: 'Original task' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 80)) })
    expect(context.state.summaryRequests).toBe(1)
    context.state.changed = true
    fireEvent.dragEnd(source, { dataTransfer: context.dataTransfer })
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(2)
  })

  it.each(['task', 'column'])('defers and combines realtime hints until a %s drag is cancelled', async resource => {
    const context = setupDragWorkspace()
    await context.ready()
    const source = resource === 'task'
      ? screen.getByRole('article', { name: 'Original task' })
      : screen.getByRole('region', { name: 'Original column' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    context.state.changed = true
    context.notify()
    context.notify()
    act(() => realtime.listener({ reason: 'reconnected', boardId: 'board-a' }))
    expect(context.state.summaryRequests).toBe(1)
    expect(source).toBeInTheDocument()
    expect(source).toHaveClass('is-dragging')

    fireEvent.dragEnd(source, { dataTransfer: context.dataTransfer })

    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(2)
    expect(context.state.columnRequests).toBe(2)
  })

  it.each(['task', 'column'])('holds pending hints until the %s drop mutation finishes', async resource => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishMutation: (response: Response) => void = () => {}
    context.state.mutationResponse = new Promise<Response>(resolve => { finishMutation = resolve })
    const source = resource === 'task'
      ? screen.getByRole('article', { name: 'Original task' })
      : screen.getByRole('region', { name: 'Original column' })
    const target = screen.getByRole('region', { name: 'Target column' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    context.notify()
    fireEvent.drop(target, { dataTransfer: context.dataTransfer })
    await waitFor(() => expect(context.fetcher.mock.calls.some(([, init]) => init?.method === 'PATCH')).toBe(true))
    fireEvent.dragEnd(source, { dataTransfer: context.dataTransfer })
    context.notify()
    expect(context.state.summaryRequests).toBe(1)

    context.state.changed = true
    await act(async () => finishMutation(new Response(null, { status: 204 })))

    await screen.findByRole('article', { name: 'Latest task' })
    await waitFor(() => expect(context.state.summaryRequests).toBe(2))
  })

  it.each(['task', 'column'])('invalidates a workspace response already in flight when a %s drag starts', async resource => {
    const context = setupDragWorkspace()
    await context.ready()
    let finishColumns: (response: Response) => void = () => {}
    context.state.pendingColumns = new Promise<Response>(resolve => { finishColumns = resolve })
    context.notify()
    await waitFor(() => expect(context.state.columnRequests).toBe(2))
    const source = resource === 'task'
      ? screen.getByRole('article', { name: 'Original task' })
      : screen.getByRole('region', { name: 'Original column' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    await act(async () => finishColumns(context.json([
      { id: 'column-a', boardId: 'board-a', name: 'Obsolete column', order: 1, version: 3, isActive: true },
    ])))
    expect(source).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Obsolete column' })).not.toBeInTheDocument()

    context.state.changed = true
    fireEvent.dragEnd(source, { dataTransfer: context.dataTransfer })

    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(3)
  })

  it('preserves the dragged task version and recovers when another user changes the same task', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    const source = screen.getByRole('article', { name: 'Original task' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    context.state.changed = true
    context.state.mutationResponse = Promise.resolve(context.json({ title: 'Task was modified by another user.' }, 409))
    context.notify()

    fireEvent.drop(screen.getByRole('region', { name: 'Target column' }), { dataTransfer: context.dataTransfer })

    await screen.findByText('Task was modified by another user.')
    expect(context.fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-a/tasks/task-a/position',
      expect.objectContaining({ method: 'PATCH', body: JSON.stringify({ order: 1, targetColumnId: 'column-b', version: 2 }) }),
    )
    await screen.findByRole('article', { name: 'Latest task' })
    await waitFor(() => expect(context.state.summaryRequests).toBe(2))
  })

  it('does not defer subscription revocation during a drag', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    const source = screen.getByRole('article', { name: 'Original task' })
    fireEvent.dragStart(source, { dataTransfer: context.dataTransfer })
    context.notify()
    context.state.denied = true
    act(() => realtime.listener({ reason: 'subscription-unavailable', boardId: 'board-a' }))
    expect(source).not.toBeInTheDocument()
    await waitFor(() => expect(context.state.summaryRequests).toBe(2))
    await screen.findByText('This board could not be loaded.')
    context.state.denied = false
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
    await context.ready()
    context.state.changed = true
    context.notify()
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(4)
  })

  it('discards a cancelled board drag and its pending hint when navigating to another board', async () => {
    const context = setupDragWorkspace()
    await context.ready()
    fireEvent.dragStart(screen.getByRole('article', { name: 'Original task' }), { dataTransfer: context.dataTransfer })
    context.notify()
    fireEvent.click(screen.getByRole('button', { name: 'Switch board' }))
    await waitFor(() => expect(context.state.summaryRequests).toBe(2))
    await context.ready()
    context.state.changed = true
    act(() => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-b', taskId: 'task-a', reason: 'updated',
    } }))
    await screen.findByRole('article', { name: 'Latest task' })
    expect(context.state.summaryRequests).toBe(3)
  })

  it.each(['reconnected', 'created', 'updated', 'deactivated', 'reactivated', 'deleted', 'moved', 'future-reason'])('reloads statuses and dependent task and board data for %s', async reason => {
    let changed = false
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: changed ? 'Latest board' : 'Original board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: changed ? 'Overdue' : 'Ongoing',
      })
      if (url.endsWith('/columns')) return json([{
        id: 'column-a', boardId: 'board-a', name: changed ? 'Latest column' : 'Column', order: 1, version: changed ? 3 : 2, isActive: true,
      }])
      if (url.endsWith('/statuses')) return json([{
        id: 'status-a', boardId: 'board-a', name: changed ? 'Latest status' : 'Original status', version: changed ? 3 : 2, isActive: true,
      }])
      if (url.includes('/tasks?')) return json([{
        id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
        title: changed ? 'Latest task' : 'Original task', order: changed ? 2 : 1, version: changed ? 3 : 2,
        dueDate: '2026-12-01T00:00:00Z', isActive: true, assigneeUserId: null,
      }])
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('article', { name: 'Original task' })
    fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
    await within(screen.getByRole('list', { name: 'Task statuses' })).findByText('Original status')
    changed = true
    act(() => realtime.listener(reason === 'reconnected'
      ? { reason: 'reconnected', boardId: 'board-a' }
      : { reason: 'tasks-change', notification: { projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason } }))
    expect(await screen.findByRole('article', { name: 'Latest task' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Latest board', level: 1 })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Latest column' })).toBeInTheDocument()
    expect(screen.getAllByText('Overdue').length).toBeGreaterThan(0)
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).getByText('Latest status')).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).queryByText('Original status')).not.toBeInTheDocument()
    for (const suffix of ['/workspace-summary', '/columns', '/statuses', '/tasks?']) {
      expect(fetcher.mock.calls.filter(([url]) => String(url).includes(suffix))).toHaveLength(2)
    }
  })
  it.each([
    { editing: false, failRefresh: false },
    { editing: false, failRefresh: true },
    { editing: true, failRefresh: false },
  ])('preserves drafts across task refreshes (editing=$editing, failure=$failRefresh)', async ({ editing, failRefresh }) => {
    let changed = false
    let pendingRead: Promise<Response> | undefined
    let finishRead!: (response: Response) => void
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const task = () => ({
      id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
      title: changed ? 'Latest task' : 'Original task', description: changed ? 'Latest description' : 'Original description',
      order: 1, version: changed ? 3 : 2, dueDate: '2026-12-01T00:00:00Z', isActive: true, assigneeUserId: null,
    })
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Ongoing',
      })
      if (url.endsWith('/columns')) return json([{
        id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 2, isActive: true,
      }])
      if (url.endsWith('/statuses')) return json([{
        id: 'status-a', boardId: 'board-a', name: 'Open', version: 2, isActive: true,
      }])
      if (url.includes('/tasks?')) return json([task()])
      if (url.endsWith('/tasks/task-a')) return pendingRead ?? json(task())
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: /Open Original task details/ }))
    await screen.findByText('Original description')
    const commentInput = screen.getByLabelText('Add a comment')
    if (editing) {
      fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
      fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Unsaved draft' } })
    } else {
      fireEvent.change(commentInput, { target: { value: 'Unsent comment draft' } })
      pendingRead = new Promise(resolve => { finishRead = resolve })
    }
    changed = true
    // The last ID in a coalesced hint need not be the open task's ID.
    act(() => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'another-task', reason: 'updated',
    } }))
    await screen.findByRole('article', { name: 'Latest task' })
    if (!editing) {
      await waitFor(() => expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-a'))).toHaveLength(2))
      expect(screen.getByLabelText('Add a comment')).toBe(commentInput)
      expect(commentInput).toHaveValue('Unsent comment draft')
      await act(async () => finishRead(failRefresh ? new Response(JSON.stringify({ error: 'Refresh failed.' }), {
        status: 500, headers: { 'content-type': 'application/json' },
      }) : json(task())))
      if (failRefresh) {
        const retry = await screen.findByRole('button', { name: 'Refresh task' })
        expect(screen.getByText('Original description')).toBeInTheDocument()
        expect(screen.queryByText('Task unavailable')).not.toBeInTheDocument()
        expect(commentInput).toBeInTheDocument()
        expect(commentInput).toHaveValue('Unsent comment draft')
        pendingRead = undefined
        fireEvent.click(retry)
      }
    }
    if (editing) {
      expect(screen.getByLabelText('Task title')).toHaveValue('Unsaved draft')
      await waitFor(() => expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-a'))).toHaveLength(2))
      vi.spyOn(window, 'confirm').mockReturnValueOnce(true)
      fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
    }
    expect(await screen.findByText('Latest description')).toBeInTheDocument()
    if (!editing) {
      expect(screen.getByLabelText('Add a comment')).toBe(commentInput)
      expect(commentInput).toHaveValue('Unsent comment draft')
    }
    await waitFor(() => expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-a'))).toHaveLength(editing || failRefresh ? 3 : 2))
  })

  it.each([
    { endpoint: '/workspace-summary', status: 503, mode: 'draft' },
    { endpoint: '/columns', status: 503, mode: 'draft' },
    { endpoint: '/statuses', status: 503, mode: 'draft' },
    { endpoint: '/tasks?', status: 503, mode: 'draft' },
    { endpoint: '/workspace-summary', status: 0, mode: 'draft' },
    { endpoint: '/workspace-summary', status: 503, mode: 'pending success' },
    { endpoint: '/workspace-summary', status: 503, mode: 'pending failure' },
    { endpoint: '/workspace-summary', status: 403, mode: 'draft' },
    { endpoint: '/workspace-summary', status: 404, mode: 'draft' },
    { endpoint: '/workspace-summary', status: 503, mode: 'cleared draft' },
  ])('handles a workspace failure without losing comment work ($endpoint, $status, $mode)', async ({ endpoint, status, mode }) => {
    let workspaceFails = false
    const json = (body: unknown, responseStatus = 200) => new Response(JSON.stringify(body), {
      status: responseStatus, headers: { 'content-type': 'application/json' },
    })
    const task = {
      id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
      title: 'Task', description: 'Task description', order: 1, version: 2, isActive: true,
      dueDate: '2099-01-01T00:00:00Z', assigneeUserId: null,
    }
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (workspaceFails && url.includes(endpoint)) {
        if (status === 0) throw new Error('Network unavailable')
        return json({ error: 'Workspace refresh failed.' }, status)
      }
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Ongoing',
      })
      if (url.endsWith('/columns')) return json([{ id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 2, isActive: true }])
      if (url.endsWith('/statuses')) return json([{ id: 'status-a', boardId: 'board-a', name: 'Open', version: 2, isActive: true }])
      if (url.includes('/tasks?')) return json([task])
      if (url.endsWith('/tasks/task-a')) return json(task)
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: /^Open Task details/ }))
    const input = await screen.findByLabelText('Add a comment')
    fireEvent.change(input, { target: { value: 'My unsent comment' } })
    if (mode === 'cleared draft') fireEvent.change(input, { target: { value: '' } })
    const created = {
      id: 'created-comment', authorUserId: 'author', authorDisplayName: 'Author', content: 'My unsent comment',
      createdAt: '2026-10-21T01:00:00Z', updatedAt: '2026-10-21T01:00:00Z', isEdited: false, replyCount: 0,
    }
    let finishPost!: (comment: typeof created) => void
    let failPost!: (error: Error) => void
    if (mode.startsWith('pending')) {
      vi.mocked(createTaskComment).mockReturnValue(new Promise((resolve, reject) => { finishPost = resolve; failPost = reject }))
      fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    }
    workspaceFails = true
    act(() => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'another-task', reason: 'updated',
    } }))
    await screen.findByRole('heading', { name: 'Board unavailable' })
    const shouldPreserve = (status === 0 || status >= 500) && mode !== 'cleared draft'
    if (shouldPreserve) {
      expect(screen.getByRole('dialog')).toBeInTheDocument()
      expect(screen.getByLabelText('Add a comment')).toBe(input)
      expect(input).toHaveValue('My unsent comment')
      expect(input).toBeDisabled()
      if (mode === 'pending success') await act(async () => finishPost(created))
      if (mode === 'pending failure') await act(async () => failPost(new Error('Post failed')))
      workspaceFails = false
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
      await waitFor(() => expect(screen.getByLabelText('Add a comment')).toBeEnabled())
      if (mode === 'pending success') {
        expect(screen.getByLabelText('Add a comment')).toHaveValue('')
        expect(screen.getByText(created.content)).toBeInTheDocument()
      } else {
        expect(screen.getByLabelText('Add a comment')).toBe(input)
        expect(input).toHaveValue('My unsent comment')
      }
      expect(createTaskComment).toHaveBeenCalledTimes(mode.startsWith('pending') ? 1 : 0)
    } else {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    }
  })
})

function setupDragWorkspace() {
  const state = {
    changed: false,
    statusName: 'Open',
    boardStatus: 'Ongoing',
    denied: false,
    summaryRequests: 0,
    columnRequests: 0,
    pendingColumns: null as Promise<Response> | null,
    mutationResponse: null as Promise<Response> | null,
  }
  const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
    status, headers: { 'content-type': 'application/json' },
  })
  const fetcher = vi.fn<typeof fetch>(async (input, init) => {
    const url = String(input)
    if (init?.method === 'PATCH') return state.mutationResponse ?? new Response(null, { status: 204 })
    if (url.endsWith('/workspace-summary')) {
      state.summaryRequests++
      if (state.denied) return json({ title: 'Board not found.' }, 404)
      return json({ id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: state.boardStatus })
    }
    if (url.endsWith('/columns')) {
      state.columnRequests++
      if (state.columnRequests === 2 && state.pendingColumns) return state.pendingColumns
      return json([
        { id: 'column-a', boardId: 'board-a', name: 'Original column', order: 1, version: 2, isActive: true },
        { id: 'column-b', boardId: 'board-a', name: 'Target column', order: 2, version: 2, isActive: true },
      ])
    }
    if (url.endsWith('/statuses')) return json([{ id: 'status-a', boardId: 'board-a', name: state.statusName, version: 2, isActive: true }])
    if (url.endsWith('/tasks/task-a')) return json({ id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a', title: 'Original task', description: 'Original description', order: 1, version: 2, dueDate: '2026-12-01T00:00:00Z', isActive: true, assigneeUserId: null })
    if (url.includes('/tasks?')) {
      if (url.includes('columnId=column-b')) return json([])
      return json([{ id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
        title: state.changed ? 'Latest task' : 'Original task', order: 1, version: state.changed ? 3 : 2,
        dueDate: '2026-12-01T00:00:00Z', isActive: true, assigneeUserId: null }])
    }
    return json([])
  })
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
    <SwitchBoardButton />
    <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
  </MemoryRouter>)
  return {
    state, fetcher, json,
    ready: () => screen.findByRole('article', { name: 'Original task' }),
    dataTransfer: { effectAllowed: '', dropEffect: '', setData: vi.fn(), getData: vi.fn(() => 'column-a') },
    notify: () => act(() => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason: 'updated',
    } })),
  }
}

function SwitchBoardButton() {
  const navigate = useNavigate()
  return <button type="button" onClick={() => navigate('/projects/project-a/boards/board-b')}>Switch board</button>
}
