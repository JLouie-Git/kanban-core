import { TestRouter as MemoryRouter } from './TestRouter'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { Route, Routes, useNavigate } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'

const realtime = vi.hoisted(() => ({ listener: (_event: BoardInvalidation) => {} }))
// Keep board workflow tests independent of the separately tested comments reader.
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  createTaskComment: vi.fn(),
  getTaskComments: async () => ({ items: [], nextCursor: null }),
  getTaskCommentRevisions: async () => [],
}))

vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string, listener: (event: BoardInvalidation) => void) => { realtime.listener = listener },
}))

afterEach(() => vi.unstubAllGlobals())

describe('board column synchronization through REST', () => {
  it.each(['workspace', 'local', 'local-error'])('preserves current statuses after an older %s refresh finishes', async olderRefresh => {
    let statusRequests = 0
    let columnRequests = 0
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    const olderResponse = new Promise<Response>((resolve, reject) => { finishOlder = resolve; failOlder = reject })
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const column = [{ id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 3, isActive: true }]
    const status = (name: string, isActive = true) => [{
      id: 'status-a', boardId: 'board-a', name, order: 1, version: 3, isActive, isDefault: false, outcome: 'None',
    }]
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
      })
      if (url.endsWith('/active-state')) return new Response(null, { status: 204 })
      if (url.endsWith('/columns')) {
        columnRequests++
        if (olderRefresh === 'workspace' && columnRequests === 2) return olderResponse
        return json(column)
      }
      if (url.endsWith('/statuses')) {
        statusRequests++
        if (statusRequests === 2) return olderRefresh === 'workspace' ? json(status('Old status')) : olderResponse
        return json(status(statusRequests === 1 ? 'Original status' : 'Current status', statusRequests === 1))
      }
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Column' })
    fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
    const notify = () => act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason: 'updated',
    } }))
    const deactivate = () => fireEvent.click(within(screen.getByRole('list', { name: 'Task statuses' }))
      .getByRole('button', { name: 'Deactivate' }))
    if (olderRefresh === 'workspace') notify()
    else deactivate()
    await waitFor(() => expect(statusRequests).toBe(2))
    if (olderRefresh === 'workspace') deactivate()
    else notify()
    await screen.findByText('Current status')
    await act(async () => {
      if (olderRefresh === 'local-error') failOlder(new Error('Superseded status refresh failed.'))
      else finishOlder(json(olderRefresh === 'workspace' ? column : status('Old status')))
    })
    expect(screen.getByText('Current status')).toBeInTheDocument()
    expect(screen.queryByText('Old status')).not.toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).getByRole('button', { name: 'Reactivate' })).toBeEnabled()
    expect(screen.queryByText('Unable to reach KanbanCore. Please try again.')).not.toBeInTheDocument()
  })

  it.each(['success', 'denied'])('restores the complete workspace after a mutation error during subscription recovery: %s', async outcome => {
    let summaryRequests = 0
    let columnRequests = 0
    let finishMutation: (response: Response) => void = () => {}
    let finishOlderColumns: (response: Response) => void = () => {}
    const mutation = new Promise<Response>(resolve => { finishMutation = resolve })
    const olderColumns = new Promise<Response>(resolve => { finishOlderColumns = resolve })
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
      status, headers: { 'content-type': 'application/json' },
    })
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) {
        summaryRequests++
        if (summaryRequests === 3 && outcome === 'denied') return json({ title: 'Board not found.' }, 404)
        return json({
          id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
          isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
        })
      }
      if (url.endsWith('/active-state')) return mutation
      if (url.endsWith('/columns')) {
        columnRequests++
        if (columnRequests === 2) return olderColumns
        return json([{
          id: 'column-a', boardId: 'board-a', name: 'Current column', order: 1, version: 3, isActive: true,
        }])
      }
      if (url.endsWith('/statuses')) return json([{
        id: 'status-a', boardId: 'board-a', name: 'Ready for review', order: 1, version: 3,
        isActive: true, isDefault: true, outcome: 'None',
      }])
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Current column' })
    fireEvent.click(screen.getByRole('button', { name: 'More actions for Current column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    act(() => realtime.listener({ reason: 'subscription-unavailable', boardId: 'board-a' }))
    await waitFor(() => expect(columnRequests).toBe(2))
    await act(async () => finishMutation(json({ title: 'Board not found.' }, 404)))
    await waitFor(() => expect(summaryRequests).toBe(3))
    await act(async () => finishOlderColumns(json([])))

    if (outcome === 'success') {
      expect(await screen.findByRole('heading', { name: 'Current column' })).toBeInTheDocument()
      fireEvent.click(screen.getByRole('button', { name: 'Manage statuses' }))
      expect(await screen.findByText('Ready for review')).toBeInTheDocument()
      expect(screen.queryByText('No statuses configured for this board.')).not.toBeInTheDocument()
    } else {
      expect(await screen.findByText('Board unavailable')).toBeInTheDocument()
      expect(screen.queryByRole('heading', { name: 'Current column' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Manage statuses' })).not.toBeInTheDocument()
    }
    expect(columnRequests).toBe(3)
  })

  it.each([
    ['inactive', 'success'], ['denied', 'success'], ['inactive', 'failure'], ['denied', 'failure'],
  ])('preserves %s mutation recovery after an older workspace reload finishes with %s', async (recoveryOutcome, workspaceOutcome) => {
    let summaryRequests = 0
    let columnRequests = 0
    let finishColumns: (response: Response) => void = () => {}
    let failColumns: (error: Error) => void = () => {}
    const delayedColumns = new Promise<Response>((resolve, reject) => {
      finishColumns = resolve
      failColumns = reject
    })
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
      status, headers: { 'content-type': 'application/json' },
    })
    const board = {
      id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
      isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
    }
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) {
        summaryRequests++
        if (summaryRequests === 3) return recoveryOutcome === 'denied'
          ? json({ title: 'Board not found.' }, 404)
          : json({ ...board, name: 'Inactive board', isActive: false })
        return json(board)
      }
      if (url.endsWith('/active-state')) return json({ title: 'Board not found.' }, 404)
      if (url.endsWith('/columns')) {
        columnRequests++
        if (columnRequests === 2) return delayedColumns
        return json([{ id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 3, isActive: true }])
      }
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Column' })
    act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason: 'updated',
    } }))
    await waitFor(() => expect(columnRequests).toBe(2))
    fireEvent.click(screen.getByRole('button', { name: 'More actions for Column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    await waitFor(() => expect(summaryRequests).toBe(3))
    if (recoveryOutcome === 'inactive') await screen.findByRole('heading', { name: 'Inactive board', level: 1 })
    else await screen.findByText('Board unavailable')
    expect(screen.queryByText('Loading board')).not.toBeInTheDocument()

    await act(async () => {
      if (workspaceOutcome === 'failure') failColumns(new Error('Older reload failed.'))
      else finishColumns(json([]))
    })
    if (recoveryOutcome === 'denied') expect(screen.getByText('Board unavailable')).toBeInTheDocument()
    else {
      expect(screen.getByRole('heading', { name: 'Inactive board', level: 1 })).toBeInTheDocument()
      expect(screen.getByRole('heading', { name: 'Column' })).toBeInTheDocument()
    }
    expect(screen.queryByRole('button', { name: 'Add column' })).not.toBeInTheDocument()
    expect(screen.queryByText('Loading board')).not.toBeInTheDocument()
  })

  it.each([
    ['success', 'success'], ['denied', 'success'], ['success', 'denied'], ['denied', 'denied'],
  ])('ignores an older %s mutation recovery summary after a %s workspace refresh', async (outcome, latestOutcome) => {
    let summaryRequests = 0
    let finishSummary: (response: Response) => void = () => {}
    const delayedSummary = new Promise<Response>(resolve => { finishSummary = resolve })
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
      status, headers: { 'content-type': 'application/json' },
    })
    const board = {
      id: 'board-a', projectId: 'project-a', name: 'Current board', isActive: true,
      isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
    }
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) {
        summaryRequests++
        if (summaryRequests === 3 && latestOutcome === 'denied') return json({ title: 'Board not found.' }, 404)
        return summaryRequests === 2 ? delayedSummary : json(board)
      }
      if (url.endsWith('/active-state')) return json({ title: 'Board not found.' }, 404)
      if (url.endsWith('/columns')) return json([{
        id: 'column-a', boardId: 'board-a', name: 'Current column', order: 1, version: 3, isActive: true,
      }])
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Current column' })
    fireEvent.click(screen.getByRole('button', { name: 'More actions for Current column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    await waitFor(() => expect(summaryRequests).toBe(2))
    await act(async () => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason: 'updated',
    } }))
    await waitFor(() => expect(summaryRequests).toBe(3))
    if (latestOutcome === 'success') {
      fireEvent.click(screen.getByRole('button', { name: 'Add column' }))
      fireEvent.change(screen.getByLabelText('Column name'), { target: { value: 'Current draft' } })
    } else {
      await screen.findByText('Board unavailable')
    }
    await act(async () => finishSummary(outcome === 'denied'
      ? json({ title: 'Board not found.' }, 404)
      : json({ ...board, name: 'Outdated board', isActive: false })))

    if (latestOutcome === 'success') {
      expect(screen.getByRole('heading', { name: 'Current board', level: 1 })).toBeInTheDocument()
      expect(screen.getByRole('heading', { name: 'Current column' })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Add column' })).toBeEnabled()
      expect(screen.getByLabelText('Column name')).toHaveValue('Current draft')
      expect(screen.queryByText('Board unavailable')).not.toBeInTheDocument()
    } else {
      expect(screen.getByText('Board unavailable')).toBeInTheDocument()
      expect(screen.queryByRole('heading', { name: 'Outdated board' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Add column' })).not.toBeInTheDocument()
    }
  })

  it.each(['success', 'denied'])('does not reload the previous board when a mutation finishes after navigation: %s', async outcome => {
    let finishMutation: (response: Response) => void = () => {}
    const mutation = new Promise<Response>(resolve => { finishMutation = resolve })
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      const boardId = url.includes('/boards/board-b/') ? 'board-b' : 'board-a'
      if (url.endsWith('/active-state')) return mutation
      if (url.endsWith('/workspace-summary')) return json({
        id: boardId, projectId: 'project-a', name: boardId, isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
      })
      if (url.endsWith('/columns')) return json([{
        id: `${boardId}-column`, boardId, name: `${boardId} column`, order: 1, version: 3, isActive: true,
      }])
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    function Navigation() {
      const navigate = useNavigate()
      return <button onClick={() => navigate('/projects/project-a/boards/board-b')}>Go to board B</button>
    }
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Navigation />
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'board-a column' })
    fireEvent.click(screen.getByRole('button', { name: 'More actions for board-a column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    fireEvent.click(screen.getByRole('button', { name: 'Go to board B' }))
    await screen.findByRole('heading', { name: 'board-b column' })
    const requestsBeforeCompletion = fetcher.mock.calls.length
    await act(async () => {
      finishMutation(outcome === 'success' ? new Response(null, { status: 204 }) : new Response(
        JSON.stringify({ title: 'Board not found.' }), { status: 404, headers: { 'content-type': 'application/json' } },
      ))
    })
    expect(screen.getByRole('heading', { name: 'board-b', level: 1 })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'board-b column' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'board-a column' })).not.toBeInTheDocument()
    expect(fetcher.mock.calls).toHaveLength(requestsBeforeCompletion)
  })

  it.each(['success', 'denied'])('restores the complete workspace when a local mutation finishes during subscription recovery: %s', async outcome => {
    let columnRequests = 0
    let summaryRequests = 0
    let finishMutation: (response: Response) => void = () => {}
    let finishRecovery: (response: Response) => void = () => {}
    const mutation = new Promise<Response>(resolve => { finishMutation = resolve })
    const recovery = new Promise<Response>(resolve => { finishRecovery = resolve })
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
      status, headers: { 'content-type': 'application/json' },
    })
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) {
        summaryRequests++
        if (summaryRequests > 1 && outcome === 'denied') return json({ title: 'Board not found.' }, 404)
        return json({
          id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
          isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
        })
      }
      if (url.endsWith('/active-state')) return mutation
      if (url.endsWith('/columns')) {
        columnRequests++
        if (columnRequests === 2) return recovery
        return json([{
          id: 'column-a', boardId: 'board-a', name: columnRequests === 1 ? 'Original column' : 'Recovered column',
          order: 1, version: 3, isActive: true,
        }])
      }
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Original column' })
    fireEvent.click(screen.getByRole('button', { name: 'More actions for Original column' }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    act(() => realtime.listener({ reason: 'subscription-unavailable', boardId: 'board-a' }))
    await waitFor(() => expect(columnRequests).toBe(2))
    expect(screen.queryByRole('heading', { name: 'Original column' })).not.toBeInTheDocument()

    await act(async () => { finishMutation(new Response(null, { status: 204 })) })
    await waitFor(() => expect(columnRequests).toBe(3))
    await act(async () => { finishRecovery(json([])) })

    if (outcome === 'denied') {
      expect(await screen.findByText('Board unavailable')).toBeInTheDocument()
      expect(screen.queryByRole('heading', { name: 'Recovered column' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Add column' })).not.toBeInTheDocument()
    } else {
      expect(await screen.findByRole('heading', { name: 'Recovered column' })).toBeInTheDocument()
      expect(screen.getByRole('heading', { name: 'Board', level: 1 })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Add column' })).toBeInTheDocument()
      expect(screen.queryByText('Loading board')).not.toBeInTheDocument()
    }
    expect(summaryRequests).toBe(3)
  })

  it.each(['local', 'workspace', 'local-error', 'workspace-error'])('ignores an older %s refresh after the other path loads newer columns', async olderRefresh => {
    let columnRequests = 0
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    const olderResponse = new Promise<Response>((resolve, reject) => {
      finishOlder = resolve
      failOlder = reject
    })
    const json = (body: unknown) => new Response(JSON.stringify(body), {
      headers: { 'content-type': 'application/json' },
    })
    const column = (name: string) => [{
      id: 'column-a', boardId: 'board-a', name, order: 1, version: 2, isActive: true,
    }]
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
      })
      if (url.endsWith('/active-state')) return new Response(null, { status: 204 })
      if (url.endsWith('/columns')) {
        columnRequests++
        if (columnRequests === 2) return olderResponse
        return json(column(columnRequests === 1 ? 'Original column' : 'Newest column'))
      }
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Original column' })

    const notify = () => act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason: 'updated',
    } }))
    const deactivate = () => {
      fireEvent.click(screen.getByRole('button', { name: 'More actions for Original column' }))
      fireEvent.click(screen.getByRole('menuitem', { name: 'Deactivate' }))
    }
    if (olderRefresh.startsWith('workspace')) notify()
    else deactivate()
    await waitFor(() => expect(columnRequests).toBe(2))
    if (olderRefresh.startsWith('workspace')) deactivate()
    else notify()
    await screen.findByRole('heading', { name: 'Newest column' })
    if (olderRefresh === 'workspace-error') {
      fireEvent.click(screen.getByRole('button', { name: 'Add column' }))
      fireEvent.change(screen.getByLabelText('Column name'), { target: { value: 'Preserved draft' } })
    }

    await act(async () => {
      if (olderRefresh.endsWith('error')) failOlder(new Error('Delayed refresh failed.'))
      else finishOlder(json(column('Stale column')))
    })

    expect(screen.getByRole('heading', { name: 'Newest column' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Stale column' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Refresh columns' })).not.toBeInTheDocument()
    if (olderRefresh === 'workspace-error') {
      expect(screen.getByRole('dialog', { name: 'Create column' })).toBeInTheDocument()
      expect(screen.getByLabelText('Column name')).toHaveValue('Preserved draft')
    } else {
      expect(screen.getByText('Column deactivated.')).toBeInTheDocument()
    }
  })

  it.each(['success', 'older-error', 'latest-error', 'superseded-again', 'older-pending', 'intermediate-pending', 'latest-error-pending']
    .flatMap(outcome => ['columns-change', 'tasks-change'].map(eventReason => [outcome, eventReason])))('uses the latest refresh to recover task movement when superseded: %s via %s', async (outcome, eventReason) => {
    let columnRequests = 0
    let taskRequests = 0
    let finishOlder: (response: Response) => void = () => {}
    let failOlder: (error: Error) => void = () => {}
    let finishLatest: (response: Response) => void = () => {}
    let failLatest: (error: Error) => void = () => {}
    let finishFinal: (response: Response) => void = () => {}
    const olderResponse = new Promise<Response>((resolve, reject) => { finishOlder = resolve; failOlder = reject })
    const latestResponse = new Promise<Response>((resolve, reject) => { finishLatest = resolve; failLatest = reject })
    const finalResponse = new Promise<Response>(resolve => { finishFinal = resolve })
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const column = (name: string) => [{ id: 'column-a', boardId: 'board-a', name, order: 1, version: 2, isActive: true }]
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
      })
      if (url.endsWith('/columns')) {
        columnRequests++
        if (columnRequests === 2) return olderResponse
        if (columnRequests === 3) return latestResponse
        if (columnRequests === 4) return finalResponse
        return json(column('Original column'))
      }
      if (url.includes('/tasks?')) {
        taskRequests++
        return json([{
          id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
          title: 'Review refresh ordering', order: 1, version: taskRequests === 1 ? 0 : 5,
          dueDate: '2026-12-01T00:00:00Z', isActive: true, assigneeUserId: null,
        }])
      }
      return json([])
    }))
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    fireEvent.dragStart(await screen.findByRole('article', { name: 'Review refresh ordering' }))
    await waitFor(() => expect(columnRequests).toBe(2))
    const notify = () => act(() => realtime.listener(eventReason === 'tasks-change'
      ? { reason: 'tasks-change', notification: { projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason: 'updated' } }
      : { reason: 'columns-change', notification: { projectId: 'project-a', boardId: 'board-a', reason: 'updated' } }))
    notify()
    await waitFor(() => expect(columnRequests).toBe(3))
    await act(async () => {
      if (outcome === 'older-error') failOlder(new Error('Superseded request failed.'))
      else if (outcome !== 'older-pending' && outcome !== 'latest-error-pending') finishOlder(json(column('Stale column')))
    })
    expect(screen.queryByText(/Task movement data is unavailable/)).not.toBeInTheDocument()

    if (outcome === 'superseded-again' || outcome === 'intermediate-pending') {
      notify()
      await waitFor(() => expect(columnRequests).toBe(4))
      if (outcome === 'superseded-again') await act(async () => { failLatest(new Error('Intermediate refresh failed.')) })
      expect(screen.queryByText(/Task movement data is unavailable/)).not.toBeInTheDocument()
    }
    await act(async () => {
      if (outcome.startsWith('latest-error')) failLatest(new Error('Current request failed.'))
      else if (outcome === 'superseded-again' || outcome === 'intermediate-pending') finishFinal(json(column('Newest column')))
      else finishLatest(json(column('Newest column')))
    })
    if (outcome.startsWith('latest-error')) {
      expect(await screen.findByText('Board unavailable')).toBeInTheDocument()
      expect(screen.queryByText('Task movement data refreshed. Try moving the task again.')).not.toBeInTheDocument()
      if (outcome === 'latest-error-pending') {
        await act(async () => failOlder(new Error('Obsolete request failed.')))
        expect(screen.getByText('Board unavailable')).toBeInTheDocument()
      }
    } else {
      expect(await screen.findByRole('heading', { name: 'Newest column' })).toBeInTheDocument()
      expect(screen.getByRole('article', { name: 'Review refresh ordering' })).toHaveAttribute('draggable', 'true')
      expect(await screen.findByText('Task movement data refreshed. Try moving the task again.')).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Refresh columns' })).not.toBeInTheDocument()
      if (outcome === 'older-pending' || outcome === 'intermediate-pending') {
        await act(async () => {
          if (outcome === 'older-pending') finishOlder(json(column('Stale column')))
          else finishLatest(json(column('Stale column')))
        })
        expect(screen.getByRole('heading', { name: 'Newest column' })).toBeInTheDocument()
      }
    }
  })

  it.each(['created', 'updated', 'deleted', 'restored', 'reordered', 'unknown'])('reloads authoritative columns for %s', async reason => {
    let name = 'Original column'
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      let body: unknown = []
      if (url.endsWith('/workspace-summary')) body = {
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'NotStarted',
      }
      if (url.endsWith('/columns')) body = [{
        id: 'column-a', boardId: 'board-a', name, order: 1, version: 2, isActive: true,
      }]
      return new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    await screen.findByRole('heading', { name: 'Original column' })
    const columnRequests = () => fetcher.mock.calls.filter(([url]) => String(url).endsWith('/boards/board-a/columns'))
    expect(columnRequests()).toHaveLength(1)

    name = 'Authoritative column'
    act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason,
    } }))

    await screen.findByRole('heading', { name: 'Authoritative column' })
    await waitFor(() => expect(columnRequests()).toHaveLength(2))
    expect(screen.queryByRole('heading', { name: 'Original column' })).not.toBeInTheDocument()
    // Receiving the originating client's own hint again is safe and reloads REST state.
    act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason,
    } }))
    await waitFor(() => expect(columnRequests()).toHaveLength(3))
    expect(await screen.findByRole('heading', { name: 'Authoritative column' })).toBeInTheDocument()
  })
})
