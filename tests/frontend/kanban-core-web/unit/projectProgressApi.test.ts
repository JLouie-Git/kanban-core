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

it('selects the newest eligible project with one lookup and no project-details requests', async () => {
  const project = { projectId: 'eligible', name: 'Eligible' }
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(json({
    items: [project], page: 1, pageSize: 1, totalCount: 500, totalPages: 500,
  }))
  vi.stubGlobal('fetch', fetcher)
  expect(await getDefaultProgressProject()).toEqual(project)
  expect(fetcher).toHaveBeenCalledTimes(1)
  const url = new URL(String(fetcher.mock.calls[0][0]))
  expect(url.pathname + url.search).toBe('/api/me/dashboard/projects/lookup?page=1&pageSize=1&recentFirst=true')
})

it('returns no default when the server finds no eligible projects', async () => {
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(json({ items: [], totalCount: 0, totalPages: 0 }))
  vi.stubGlobal('fetch', fetcher)
  expect(await getDefaultProgressProject()).toBeNull()
  expect(fetcher).toHaveBeenCalledTimes(1)
})

it('does not hide a network error while choosing a default', async () => {
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('Offline')))
  await expect(getDefaultProgressProject()).rejects.toThrow('Offline')
})
