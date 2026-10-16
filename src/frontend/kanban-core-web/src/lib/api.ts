import { env } from './env'
import { loadAuthSession } from '../auth/authStorage'
import { handleUnauthorized } from '../auth/authUnauthorized'

type TokenProvider = () => string | null | undefined | Promise<string | null | undefined>

export type ApiRequestOptions = Omit<RequestInit, 'body'> & {
  body?: BodyInit | Record<string, unknown> | unknown[] | null
}

export type ApiClientOptions = {
  baseUrl?: string
  fetch?: typeof fetch
  tokenProvider?: TokenProvider
  onUnauthorized?: (path: string, issuedToken: string | null) => void
}

type ApiErrorDetails = {
  status: number
  statusText: string
  message: string
  details?: unknown
}

export class ApiError extends Error {
  status: number
  statusText: string
  details?: unknown

  constructor({ status, statusText, message, details }: ApiErrorDetails) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.statusText = statusText
    this.details = details
  }
}

function normalizeBaseUrl(value: string) {
  return value.replace(/\/+$/, '')
}

function joinUrl(baseUrl: string, path: string) {
  const normalizedPath = path.replace(/^\/+/, '')
  return `${normalizeBaseUrl(baseUrl)}/${normalizedPath}`
}

function isJsonBody(body: ApiRequestOptions['body']): body is Record<string, unknown> | unknown[] {
  return (
    body !== null &&
    typeof body === 'object' &&
    !(body instanceof Blob) &&
    !(body instanceof FormData) &&
    !(body instanceof URLSearchParams) &&
    !(body instanceof ReadableStream) &&
    !(body instanceof ArrayBuffer) &&
    !ArrayBuffer.isView(body)
  )
}

function isJsonResponse(contentType: string) {
  return /\bapplication\/(?:json|[^;\s]+\+json)\b/i.test(contentType)
}

async function parseResponseBody(response: Response) {
  if (response.status === 204) {
    return undefined
  }

  const contentType = response.headers.get('content-type') ?? ''
  const text = await response.text()

  if (text.length === 0) {
    return undefined
  }

  if (isJsonResponse(contentType)) {
    try {
      return JSON.parse(text)
    } catch (error) {
      if (response.ok || !(error instanceof SyntaxError)) {
        throw error
      }

      // A malformed error body must not hide the HTTP failure status.
      return undefined
    }
  }

  return text
}

function extractErrorMessage(body: unknown, fallback: string) {
  if (typeof body === 'string') {
    return body.trim() || fallback
  }

  if (!body || typeof body !== 'object') {
    return fallback
  }

  if ('message' in body && typeof body.message === 'string') {
    return body.message
  }

  if ('error' in body && typeof body.error === 'string') {
    return body.error
  }

  if ('title' in body && typeof body.title === 'string') {
    return body.title
  }

  return fallback
}

export function createApiClient(options: ApiClientOptions = {}) {
  const baseUrl = options.baseUrl ?? env.apiBaseUrl

  async function request<TResponse>(
    path: string,
    requestOptions: ApiRequestOptions = {},
  ): Promise<TResponse> {
    const fetcher = options.fetch ?? fetch
    const headers = new Headers(requestOptions.headers)
    let body = requestOptions.body as BodyInit | null | undefined

    if (isJsonBody(requestOptions.body)) {
      headers.set('content-type', 'application/json')
      body = JSON.stringify(requestOptions.body)
    }

    const token = await options.tokenProvider?.()

    if (token) {
      headers.set('authorization', `Bearer ${token}`)
    }

    const response = await fetcher(joinUrl(baseUrl, path), {
      ...requestOptions,
      headers,
      body,
    })
    if (response.status === 401) {
      options.onUnauthorized?.(path, token ?? null)
    }

    const responseBody = await parseResponseBody(response)

    if (!response.ok) {
      throw new ApiError({
        status: response.status,
        statusText: response.statusText,
        message: extractErrorMessage(responseBody, response.statusText),
        details: responseBody,
      })
    }

    return responseBody as TResponse
  }

  return {
    request,
    get: <TResponse>(path: string, options?: ApiRequestOptions) =>
      request<TResponse>(path, { ...options, method: 'GET' }),
    post: <TResponse>(path: string, body?: ApiRequestOptions['body'], options?: ApiRequestOptions) =>
      request<TResponse>(path, { ...options, method: 'POST', body }),
    put: <TResponse>(path: string, body?: ApiRequestOptions['body'], options?: ApiRequestOptions) =>
      request<TResponse>(path, { ...options, method: 'PUT', body }),
    patch: <TResponse>(path: string, body?: ApiRequestOptions['body'], options?: ApiRequestOptions) =>
      request<TResponse>(path, { ...options, method: 'PATCH', body }),
    delete: <TResponse>(path: string, options?: ApiRequestOptions) =>
      request<TResponse>(path, { ...options, method: 'DELETE' }),
  }
}

export const apiClient = createApiClient({
  tokenProvider: () => loadAuthSession()?.token,
  onUnauthorized: handleUnauthorized,
})
