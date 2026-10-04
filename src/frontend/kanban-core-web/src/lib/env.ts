const DEFAULT_API_BASE_URL = '/api'

function normalizeBaseUrl(value: string) {
  return value.replace(/\/+$/, '')
}

export function resolveApiBaseUrl(configuredValue?: string) {
  return normalizeBaseUrl(configuredValue?.trim() || DEFAULT_API_BASE_URL)
}

const apiBaseUrl = resolveApiBaseUrl(import.meta.env.VITE_API_BASE_URL)

export const env = {
  apiBaseUrl,
}
