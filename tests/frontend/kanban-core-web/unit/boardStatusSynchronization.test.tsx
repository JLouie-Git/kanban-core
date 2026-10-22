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

describe('board status synchronization through REST', () => {
  it.each([
    null,
    'Status was modified by another user.',
    'Status order was modified by another user.',
  ])('persists status ordering or recovers the server order on conflict (message: %s)', async conflictMessage => {
    let statuses = [
      { id: 'status-a', boardId: 'board-a', name: 'Zebra', version: 2, isActive: true, outcome: 'None', order: 1 },
      { id: 'status-b', boardId: 'board-a', name: 'Alpha', version: 3, isActive: true, outcome: 'Completed', order: 2 },
    ]
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
    const fetcher = vi.fn<typeof fetch>(async (input, init) => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Ongoing',
      })
      if (url.endsWith('/statuses/status-a/order')) {
        expect(init?.method).toBe('PATCH')
        expect(JSON.parse(String(init?.body))).toEqual({ order: 2, version: 2 })
        statuses = [statuses[1], statuses[0]].map((status, index) => ({ ...status, order: index + 1, version: 4 }))
        if (conflictMessage) return json({ title: conflictMessage }, 409)
        return new Response(null, { status: 204 })
      }
      if (url.endsWith('/statuses')) return json(statuses)
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: 'Manage statuses' }))
    const list = screen.getByRole('list', { name: 'Task statuses' })
    const zebraActions = within(list).getAllByRole('listitem')[0]
    expect(within(zebraActions).getByRole('button', { name: 'Move up' })).toBeDisabled()
    fireEvent.click(within(zebraActions).getByRole('button', { name: 'Move down' }))
    await waitFor(() => expect(within(list).getAllByRole('listitem')[0]).toHaveTextContent('Alpha'))
    expect(within(list).getAllByRole('listitem')).toHaveLength(2)
    expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/statuses'))).toHaveLength(2)
    if (conflictMessage) expect(await screen.findByText(conflictMessage)).toBeInTheDocument()
    else expect(await screen.findByText('Status reordered.')).toBeInTheDocument()
  })

  it.each(['created', 'updated', 'deactivated', 'reactivated', 'deleted', 'reordered', 'completion-changed'])('reloads statuses and dependent task and board data for %s', async reason => {
    let changed = false
    const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })
    const fetcher = vi.fn<typeof fetch>(async input => {
      const url = String(input)
      if (url.endsWith('/workspace-summary')) return json({
        id: 'board-a', projectId: 'project-a', name: changed ? 'Latest board' : 'Original board', isActive: true,
        isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Ongoing',
      })
      if (url.endsWith('/columns')) return json([{
        id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 2, isActive: true,
      }])
      if (url.endsWith('/statuses')) return json([{
        id: 'status-a', boardId: 'board-a', name: changed ? 'Latest status' : 'Original status', version: changed ? 3 : 2, isActive: true,
      }])
      if (url.includes('/tasks?')) return json([{
        id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
        title: changed ? 'Latest task' : 'Original task', order: 1, version: changed ? 3 : 2,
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
    act(() => realtime.listener({ reason: 'statuses-change', notification: { projectId: 'project-a', boardId: 'board-a', reason } }))
    expect(await screen.findByRole('article', { name: 'Latest task' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Latest board', level: 1 })).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).getByText('Latest status')).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).queryByText('Original status')).not.toBeInTheDocument()
    for (const suffix of ['/workspace-summary', '/statuses', '/tasks?']) {
      expect(fetcher.mock.calls.filter(([url]) => String(url).includes(suffix))).toHaveLength(2)
    }
  })
})
