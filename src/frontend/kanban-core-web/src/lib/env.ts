const DEFAULT_API_BASE_URL = 'https://localhost:7195/api'

function normalizeBaseUrl(value: string) {
  return value.replace(/\/+$/, '')
}

function getApiRootUrl(value: string) {
  return value.replace(/\/api$/i, '')
}

const apiBaseUrl = normalizeBaseUrl(
  import.meta.env.VITE_API_BASE_URL?.trim() || DEFAULT_API_BASE_URL,
)

export const env = {
  apiBaseUrl,
  apiRootUrl: getApiRootUrl(apiBaseUrl),
}
