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

it('serializes combined filters with the same cursor and omits unused filters', async () => {
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(new Response(JSON.stringify({ items: [], hasMore: false, nextCursor: null }), {
    headers: { 'content-type': 'application/json' },
  }))
  vi.stubGlobal('fetch', fetcher)
  const filters = { actorUserId: 'actor+/ id', eventType: 'TaskUpdated', startAt: '2026-11-01T00:30:00.000Z', endAt: '2026-11-02T00:00:00.000Z', systemOnly: false }
  await getActivities('/projects/project/activities', 'opaque+/ cursor', filters)
  const params = new URL(String(fetcher.mock.calls[0][0])).searchParams
  expect(Object.fromEntries(params)).toEqual({ pageSize: '20', cursor: 'opaque+/ cursor', actorUserId: filters.actorUserId, eventType: filters.eventType, startAt: filters.startAt, endAt: filters.endAt })
})

it('sends systemOnly without an actor ID', async () => {
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(new Response(JSON.stringify({ items: [], hasMore: false, nextCursor: null }), {
    headers: { 'content-type': 'application/json' },
  }))
  vi.stubGlobal('fetch', fetcher)
  await getActivities('/projects/project/activities', null, { systemOnly: true })
  const params = new URL(String(fetcher.mock.calls[0][0])).searchParams
  expect(Object.fromEntries(params)).toEqual({ pageSize: '20', systemOnly: 'true' })
})
