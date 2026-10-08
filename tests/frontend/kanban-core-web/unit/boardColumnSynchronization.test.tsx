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
  it.each(['local', 'workspace', 'local-error'])('ignores an older %s refresh after the other path loads newer columns', async olderRefresh => {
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
    if (olderRefresh === 'workspace') notify()
    else deactivate()
    await waitFor(() => expect(columnRequests).toBe(2))
    if (olderRefresh === 'workspace') deactivate()
    else notify()
    await screen.findByRole('heading', { name: 'Newest column' })

    await act(async () => {
      if (olderRefresh === 'local-error') failOlder(new Error('Delayed refresh failed.'))
      else finishOlder(json(column('Stale column')))
    })

    expect(screen.getByRole('heading', { name: 'Newest column' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Stale column' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Refresh columns' })).not.toBeInTheDocument()
    expect(screen.getByText('Column deactivated.')).toBeInTheDocument()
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
