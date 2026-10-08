import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'

const realtime = vi.hoisted(() => ({ listener: (_event: BoardInvalidation) => {} }))
vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string, listener: (event: BoardInvalidation) => void) => { realtime.listener = listener },
}))

afterEach(() => vi.unstubAllGlobals())

describe('board column synchronization through REST', () => {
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

  it.each(['success', 'older-error', 'latest-error', 'superseded-again'])('uses the latest refresh to recover task movement when superseded: %s', async outcome => {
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
    act(() => realtime.listener({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason: 'updated',
    } }))
    await waitFor(() => expect(columnRequests).toBe(3))
    await act(async () => {
      if (outcome === 'older-error') failOlder(new Error('Superseded request failed.'))
      else finishOlder(json(column('Stale column')))
    })
    expect(screen.queryByText(/Task movement data is unavailable/)).not.toBeInTheDocument()

    if (outcome === 'superseded-again') {
      act(() => realtime.listener({ reason: 'columns-change', notification: {
        projectId: 'project-a', boardId: 'board-a', reason: 'updated',
      } }))
      await waitFor(() => expect(columnRequests).toBe(4))
      await act(async () => { failLatest(new Error('Intermediate refresh failed.')) })
      expect(screen.queryByText(/Task movement data is unavailable/)).not.toBeInTheDocument()
    }
    await act(async () => {
      if (outcome === 'latest-error') failLatest(new Error('Current request failed.'))
      else if (outcome === 'superseded-again') finishFinal(json(column('Newest column')))
      else finishLatest(json(column('Newest column')))
    })
    if (outcome === 'latest-error') {
      expect(await screen.findByText('Board unavailable')).toBeInTheDocument()
      expect(screen.queryByText('Task movement data refreshed. Try moving the task again.')).not.toBeInTheDocument()
    } else {
      expect(await screen.findByRole('heading', { name: 'Newest column' })).toBeInTheDocument()
      expect(screen.getByRole('article', { name: 'Review refresh ordering' })).toHaveAttribute('draggable', 'true')
      expect(screen.getByText('Task movement data refreshed. Try moving the task again.')).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Refresh columns' })).not.toBeInTheDocument()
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
