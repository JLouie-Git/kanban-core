import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'

const realtime = vi.hoisted(() => ({ listener: (_event: BoardInvalidation) => {} }))
vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string, listener: (event: BoardInvalidation) => void) => { realtime.listener = listener },
}))

afterEach(() => vi.unstubAllGlobals())

describe('board task synchronization through REST', () => {
  it.each(['created', 'updated', 'deactivated', 'reactivated', 'deleted', 'moved', 'future-reason'])('reloads statuses and dependent task and board data for %s', async reason => {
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
    act(() => realtime.listener({ reason: 'tasks-change', notification: { projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason } }))
    expect(await screen.findByRole('article', { name: 'Latest task' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Latest board', level: 1 })).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).getByText('Latest status')).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Task statuses' })).queryByText('Original status')).not.toBeInTheDocument()
    for (const suffix of ['/workspace-summary', '/statuses', '/tasks?']) {
      expect(fetcher.mock.calls.filter(([url]) => String(url).includes(suffix))).toHaveLength(2)
    }
  })
  it.each([false, true])('refreshes open task details while preserving an editing draft: %s', async editing => {
    let changed = false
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
      if (url.endsWith('/tasks/task-a')) return json(task())
      return json([])
    })
    vi.stubGlobal('fetch', fetcher)
    render(<MemoryRouter initialEntries={['/projects/project-a/boards/board-a']}>
      <Routes><Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} /></Routes>
    </MemoryRouter>)
    fireEvent.click(await screen.findByRole('button', { name: /Open Original task details/ }))
    await screen.findByText('Original description')
    if (editing) {
      fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
      fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Unsaved draft' } })
    }
    changed = true
    // The last ID in a coalesced hint need not be the open task's ID.
    act(() => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'another-task', reason: 'updated',
    } }))
    await screen.findByRole('article', { name: 'Latest task' })
    if (editing) {
      expect(screen.getByLabelText('Task title')).toHaveValue('Unsaved draft')
      expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-a'))).toHaveLength(1)
      fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
    }
    expect(await screen.findByText('Latest description')).toBeInTheDocument()
    await waitFor(() => expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/tasks/task-a'))).toHaveLength(2))
  })

})
