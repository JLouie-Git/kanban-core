import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  blockAuthenticationUntilCurrentRefreshSettles,
  login,
  logout,
  refresh,
  SupersededAuthenticationError,
} from '@app/auth/authApi'
import { isUnauthorizedForCurrentSession } from '@app/auth/authUnauthorized'
import { ApiError, createApiClient } from '@app/lib/api'
import { resolveApiBaseUrl } from '@app/lib/env'

function jsonResponse(body: unknown, init: ResponseInit = {}) {
  return new Response(JSON.stringify(body), {
    ...init,
    headers: {
      'content-type': 'application/json',
      ...init.headers,
    },
  })
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('api client', () => {
  it('ignores unauthorized responses issued by a superseded session', () => {
    expect(isUnauthorizedForCurrentSession('old-token', 'new-token')).toBe(false)
    expect(isUnauthorizedForCurrentSession('current-token', 'current-token')).toBe(true)
  })

  it('uses a deployable same-origin API base URL when no override is provided', () => {
    expect(resolveApiBaseUrl()).toBe('/api')
    expect(resolveApiBaseUrl('   ')).toBe('/api')
  })

  it('normalizes an explicitly configured API base URL', () => {
    expect(resolveApiBaseUrl(' https://api.example.com/api/ '))
      .toBe('https://api.example.com/api')
  })

  it('uses the API base URL configured for tests', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ ok: true }),
    )
    const client = createApiClient({ fetch: fetcher })

    await client.get('/boards')

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('builds requests from the configured API base URL', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ ok: true }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api/',
      fetch: fetcher,
    })

    await client.get('/boards')

    expect(fetcher).toHaveBeenCalledWith(
      'http://localhost:5000/api/boards',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('serializes JSON request bodies', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ id: 'board-1' }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await client.post('/boards', { name: 'Launch' })

    const requestInit = fetcher.mock.calls[0]?.[1]

    expect(requestInit?.body).toBe(JSON.stringify({ name: 'Launch' }))
    expect((requestInit?.headers as Headers).get('content-type')).toBe(
      'application/json',
    )
  })

  it('sends BufferSource request bodies without JSON serialization', async () => {
    const body = new Uint8Array([1, 2, 3])
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ uploaded: true }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await client.put('/attachments/file-1', body)

    const requestInit = fetcher.mock.calls[0]?.[1]

    expect(requestInit?.body).toBe(body)
    expect((requestInit?.headers as Headers).get('content-type')).toBeNull()
  })

  it('sends ReadableStream request bodies without JSON serialization', async () => {
    const body = new ReadableStream()
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ uploaded: true }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await client.post('/attachments', body)

    const requestInit = fetcher.mock.calls[0]?.[1]

    expect(requestInit?.body).toBe(body)
    expect((requestInit?.headers as Headers).get('content-type')).toBeNull()
  })

  it('attaches bearer tokens when a token provider returns one', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ email: 'user@example.com' }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
      tokenProvider: () => 'access-token',
    })

    await client.get('/me')

    const requestInit = fetcher.mock.calls[0]?.[1]

    expect((requestInit?.headers as Headers).get('authorization')).toBe(
      'Bearer access-token',
    )
  })

  it('returns undefined for successful empty responses', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(null, { status: 204 }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.delete('/boards/board-1')).resolves.toBeUndefined()
  })

  it('returns undefined for empty JSON success responses', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(null, {
        status: 200,
        headers: { 'content-type': 'application/json' },
      }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.get('/boards')).resolves.toBeUndefined()
  })

  it('supports PATCH requests with JSON bodies', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({ name: 'Updated board' }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await client.patch('/boards/board-1', { name: 'Updated board' })

    expect(fetcher).toHaveBeenCalledWith(
      'http://localhost:5000/api/boards/board-1',
      expect.objectContaining({
        body: JSON.stringify({ name: 'Updated board' }),
        method: 'PATCH',
      }),
    )
  })

  it('throws consistent ApiError instances for failed responses', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse(
        { title: 'Validation failed', errors: { name: ['Name is required.'] } },
        { status: 400, statusText: 'Bad Request' },
      ),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.post('/boards', {})).rejects.toMatchObject({
      name: 'ApiError',
      message: 'Validation failed',
      status: 400,
      statusText: 'Bad Request',
      details: {
        title: 'Validation failed',
        errors: { name: ['Name is required.'] },
      },
    } satisfies Partial<ApiError>)
  })

  it('parses structured +json error responses', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse(
        { title: 'Not authorized', traceId: 'trace-1' },
        {
          status: 401,
          statusText: 'Unauthorized',
          headers: { 'content-type': 'application/problem+json' },
        },
      ),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.get('/me')).rejects.toMatchObject({
      message: 'Not authorized',
      details: { title: 'Not authorized', traceId: 'trace-1' },
      status: 401,
    } satisfies Partial<ApiError>)
  })

  it('uses backend error fields as readable error messages', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse(
        { error: 'Invalid username or password.' },
        { status: 401, statusText: 'Unauthorized' },
      ),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.post('/auth/login', {})).rejects.toMatchObject({
      message: 'Invalid username or password.',
      status: 401,
    } satisfies Partial<ApiError>)
  })

  it('preserves plain-text error response messages', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response('Workspace quota exceeded', {
        status: 429,
        statusText: 'Too Many Requests',
        headers: { 'content-type': 'text/plain' },
      }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.post('/boards', { name: 'Launch' })).rejects.toMatchObject({
      message: 'Workspace quota exceeded',
      details: 'Workspace quota exceeded',
      status: 429,
    } satisfies Partial<ApiError>)
  })

  it.each([
    { status: 401, statusText: 'Unauthorized', contentType: 'application/json' },
    { status: 500, statusText: 'Internal Server Error', contentType: 'application/problem+json' },
  ])('preserves HTTP $status when its JSON error body is malformed', async ({ status, statusText, contentType }) => {
    const onUnauthorized = vi.fn()
    const client = createApiClient({
      fetch: vi.fn<typeof fetch>().mockResolvedValue(new Response('{', {
        status,
        statusText,
        headers: { 'content-type': contentType },
      })),
      tokenProvider: () => 'issued-token',
      onUnauthorized,
    })

    await expect(client.get('/me')).rejects.toMatchObject({
      name: 'ApiError',
      status,
      statusText,
      message: statusText,
      details: undefined,
    } satisfies Partial<ApiError>)

    if (status === 401) {
      expect(onUnauthorized).toHaveBeenCalledExactlyOnceWith('/me', 'issued-token')
    } else {
      expect(onUnauthorized).not.toHaveBeenCalled()
    }
  })

  it('still rejects malformed JSON in successful responses', async () => {
    const client = createApiClient({
      fetch: vi.fn<typeof fetch>().mockResolvedValue(new Response('{', {
        headers: { 'content-type': 'application/json' },
      })),
    })

    await expect(client.get('/me')).rejects.toBeInstanceOf(SyntaxError)
  })

  it.each([200, 401])('preserves body-read cancellation for HTTP %i', async status => {
    const cancellationError = new DOMException('Body read aborted', 'AbortError')
    const response = new Response(null, { status })
    vi.spyOn(response, 'text').mockRejectedValue(cancellationError)
    const onUnauthorized = vi.fn()
    const client = createApiClient({
      fetch: vi.fn<typeof fetch>().mockResolvedValue(response),
      tokenProvider: () => 'issued-token',
      onUnauthorized,
    })

    await expect(client.get('/me')).rejects.toBe(cancellationError)

    if (status === 401) {
      expect(onUnauthorized).toHaveBeenCalledExactlyOnceWith('/me', 'issued-token')
    } else {
      expect(onUnauthorized).not.toHaveBeenCalled()
    }
  })

  it('throws structured ApiError for empty JSON error responses', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(null, {
        status: 500,
        statusText: 'Internal Server Error',
        headers: { 'content-type': 'application/json' },
      }),
    )
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
    })

    await expect(client.get('/boards')).rejects.toMatchObject({
      message: 'Internal Server Error',
      status: 500,
      statusText: 'Internal Server Error',
      details: undefined,
    } satisfies Partial<ApiError>)
  })
})

describe('auth API', () => {
  it('shares concurrent refresh requests to avoid refresh-token rotation races', async () => {
    let resolveRefresh!: (response: Response) => void
    const refreshResponse = new Promise<Response>((resolve) => {
      resolveRefresh = resolve
    })
    const fetcher = vi.fn<typeof fetch>().mockReturnValue(refreshResponse)
    vi.stubGlobal('fetch', fetcher)

    const first = refresh()
    const second = refresh()

    resolveRefresh(jsonResponse({
      token: 'rotated-access-token',
      expiresAt: '2099-01-01T00:00:00.000Z',
    }))

    await expect(Promise.all([first, second])).resolves.toEqual([
      {
        token: 'rotated-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      },
      {
        token: 'rotated-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      },
    ])

    expect(fetcher).toHaveBeenCalledTimes(1)
    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/auth/refresh',
      expect.objectContaining({ credentials: 'include', method: 'POST' }),
    )
  })

  it('reports the token that issued an unauthorized request', async () => {
    let resolveRequest!: (response: Response) => void
    const fetcher = vi.fn<typeof fetch>().mockReturnValue(
      new Promise<Response>((resolve) => {
        resolveRequest = resolve
      }),
    )
    const onUnauthorized = vi.fn()
    let currentToken = 'old-access-token'
    const client = createApiClient({
      baseUrl: 'http://localhost:5000/api',
      fetch: fetcher,
      tokenProvider: () => currentToken,
      onUnauthorized,
    })

    const oldRequest = client.get('/boards')
    currentToken = 'new-access-token'
    resolveRequest(new Response(null, {
      status: 401,
      statusText: 'Unauthorized',
    }))

    await expect(oldRequest).rejects.toMatchObject({ status: 401 })
    expect(onUnauthorized).toHaveBeenCalledWith('/boards', 'old-access-token')
  })

  it('serializes refresh-token rotation across browser tabs', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse({
      token: 'rotated-access-token',
      expiresAt: '2099-01-01T00:00:00.000Z',
    }))
    const request = vi.fn(async (
      _name: string,
      callback: () => Promise<unknown>,
    ) => callback())

    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('navigator', {
      ...navigator,
      locks: { request },
    })

    await refresh()

    expect(request).toHaveBeenCalledTimes(1)
    expect(request).toHaveBeenCalledWith(
      'kanban-core-refresh-token-rotation',
      expect.any(Function),
    )
    expect(fetcher).toHaveBeenCalledTimes(1)
  })

  it('serializes logout before login across browser tabs', async () => {
    let resolveLogout!: (response: Response) => void
    const fetcher = vi.fn<typeof fetch>()
      .mockReturnValueOnce(new Promise<Response>((resolve) => {
        resolveLogout = resolve
      }))
      .mockResolvedValueOnce(jsonResponse({
        token: 'new-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
    let lockTail = Promise.resolve<unknown>(undefined)
    const request = vi.fn(<T>(
      _name: string,
      callback: () => Promise<T>,
    ) => {
      const result = lockTail.then(callback)
      lockTail = result.catch(() => undefined)
      return result
    })

    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('navigator', {
      ...navigator,
      locks: { request },
    })

    const pendingLogout = logout()
    const pendingLogin = login({
      identifier: 'kanban-user',
      password: 'Password123!',
    })

    await vi.waitFor(() => expect(fetcher).toHaveBeenCalledTimes(1))
    resolveLogout(new Response(null, { status: 204 }))

    await pendingLogout
    await expect(pendingLogin).resolves.toMatchObject({ token: 'new-access-token' })
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('cleans a superseded login before a queued login receives the refresh-cookie lock', async () => {
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({
        token: 'superseded-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse({
        token: 'new-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))
    let lockTail = Promise.resolve<unknown>(undefined)
    const request = vi.fn(<T>(
      _name: string,
      callback: () => Promise<T>,
    ) => {
      const result = lockTail.then(callback)
      lockTail = result.catch(() => undefined)
      return result
    })

    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('navigator', {
      ...navigator,
      locks: { request },
    })

    const supersededLogin = login({
      identifier: 'kanban-user',
      password: 'OldPassword123!',
    }, () => false)
    const supersededExpectation = expect(supersededLogin)
      .rejects.toBeInstanceOf(SupersededAuthenticationError)
    const queuedLogin = login({
      identifier: 'kanban-user',
      password: 'NewPassword123!',
    })

    await supersededExpectation
    await expect(queuedLogin).resolves.toMatchObject({ token: 'new-access-token' })
    expect(fetcher.mock.calls.map(([url]) => url)).toEqual([
      'https://localhost:7195/api/auth/login',
      'https://localhost:7195/api/auth/logout',
      'https://localhost:7195/api/auth/login',
    ])
  })

  it('waits for an in-flight refresh before login without browser locks', async () => {
    let resolveRefresh!: (response: Response) => void
    const fetcher = vi.fn<typeof fetch>()
      .mockReturnValueOnce(new Promise<Response>((resolve) => {
        resolveRefresh = resolve
      }))
      .mockResolvedValueOnce(jsonResponse({
        token: 'new-access-token',
        expiresAt: '2099-01-01T00:00:00.000Z',
      }))

    vi.stubGlobal('fetch', fetcher)
    vi.stubGlobal('navigator', {
      ...navigator,
      locks: undefined,
    })

    const pendingRefresh = refresh()
    blockAuthenticationUntilCurrentRefreshSettles()
    const pendingLogin = login({
      identifier: 'kanban-user',
      password: 'Password123!',
    })

    await vi.waitFor(() => expect(fetcher).toHaveBeenCalledTimes(1))
    resolveRefresh(jsonResponse({
      token: 'revoked-refresh-access-token',
      expiresAt: '2099-01-01T00:00:00.000Z',
    }))

    await pendingRefresh
    await expect(pendingLogin).resolves.toMatchObject({ token: 'new-access-token' })
    expect(fetcher).toHaveBeenCalledTimes(2)
  })
})
