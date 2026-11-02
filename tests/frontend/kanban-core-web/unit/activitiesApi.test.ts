import { afterEach, expect, it, vi } from 'vitest'
import { activityPath, getActivities } from '@app/activities/activitiesApi'

afterEach(() => vi.unstubAllGlobals())

it('encodes opaque cursors and uses the authenticated API client with the scoped path', async () => {
  const page = { items: [], hasMore: false, nextCursor: null }
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(new Response(JSON.stringify(page), {
    headers: { 'content-type': 'application/json' },
  }))
  vi.stubGlobal('fetch', fetcher)
  await expect(getActivities(activityPath({ type: 'task', boardId: 'board', taskId: 'task' }), 'opaque+/= cursor')).resolves.toEqual(page)
  const [url, options] = fetcher.mock.calls[0]
  const parsed = new URL(String(url))
  expect(parsed.pathname).toBe('/api/boards/board/tasks/task/activities')
  expect(parsed.searchParams.get('cursor')).toBe('opaque+/= cursor')
  expect(parsed.searchParams.get('pageSize')).toBe('20')
  expect(options?.method).toBe('GET')
})
