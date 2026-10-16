const DEFAULT_API_BASE_URL = '/api'

function normalizeBaseUrl(value: string) {
  return value.replace(/\/+$/, '')
}

function getApiRootUrl(value: string) {
  return value.replace(/\/api$/i, '')
}

export function resolveApiBaseUrl(configuredValue?: string) {
  return normalizeBaseUrl(configuredValue?.trim() || DEFAULT_API_BASE_URL)
}

const apiBaseUrl = resolveApiBaseUrl(import.meta.env.VITE_API_BASE_URL)

export const env = {
  apiBaseUrl,
  apiRootUrl: getApiRootUrl(apiBaseUrl),
}
