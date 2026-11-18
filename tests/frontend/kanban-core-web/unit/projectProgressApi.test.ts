import { afterEach, expect, it, vi } from 'vitest'
import { getDefaultProgressProject, getProgressProjects, getProjectOutcomes } from '@app/routes/pages/userDashboardApi'

afterEach(() => vi.unstubAllGlobals())
function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}

it('sends server search and pagination to the Phase 3 lookup and reads outcomes directly', async () => {
  const result = { items: [{ projectId: 'b', name: 'Beta' }], page: 3, pageSize: 20, totalCount: 45, totalPages: 3 }
  const counts = { unfinished: 1, completed: 2, cancelled: 0, rejected: 0, totalTasks: 3 }
  const fetcher = vi.fn<typeof fetch>().mockResolvedValueOnce(json(result)).mockResolvedValueOnce(json(counts))
  vi.stubGlobal('fetch', fetcher)
  expect(await getProgressProjects(' Beta & launch ', 3)).toEqual({ ...result, page: undefined, pageNumber: 3 })
  expect(await getProjectOutcomes('b')).toEqual(counts)
  const urls = fetcher.mock.calls.map(([input]) => new URL(String(input)))
  expect(urls[0].pathname).toBe('/api/me/dashboard/projects/lookup')
  expect(urls[0].searchParams.get('search')).toBe('Beta & launch')
  expect(urls[0].searchParams.get('page')).toBe('3')
  expect(urls[0].searchParams.get('pageSize')).toBe('20')
  expect(urls[1].pathname).toBe('/api/me/dashboard/projects/b/outcomes')
})

it('finds the newest eligible active project beyond the preview and past former memberships', async () => {
  const requested: string[] = []
  const fetcher = vi.fn<typeof fetch>(async input => {
    const url = new URL(String(input))
    requested.push(url.pathname + url.search)
    if (url.pathname === '/api/projects') {
      const page = Number(url.searchParams.get('page'))
      return json({ items: [{ id: page === 1 ? 'former' : 'eligible', name: 'Project', isActive: true }], page, totalPages: 2 })
    }
    if (url.pathname === '/api/projects/former') return json({ isActive: true, isActiveMember: false })
    if (url.pathname === '/api/projects/eligible') return json({ isActive: true, isActiveMember: true, name: 'Eligible' })
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', fetcher)
  expect(await getDefaultProgressProject()).toEqual({ projectId: 'eligible', name: 'Eligible' })
  expect(requested).toEqual(['/api/projects?page=1&pageSize=20', '/api/projects/former', '/api/projects?page=2&pageSize=20', '/api/projects/eligible'])
})

it('stops at inactive projects and handles projects removed during default selection', async () => {
  const fetcher = vi.fn<typeof fetch>()
    .mockResolvedValueOnce(json({ items: [{ id: 'gone', isActive: true }, { id: 'inactive', isActive: false }], totalPages: 1 }))
    .mockResolvedValueOnce(json({}, 404))
  vi.stubGlobal('fetch', fetcher)
  expect(await getDefaultProgressProject()).toBeNull()
  expect(fetcher).toHaveBeenCalledTimes(2)
})

it('does not hide a network error while choosing a default', async () => {
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('Offline')))
  await expect(getDefaultProgressProject()).rejects.toThrow('Offline')
})
