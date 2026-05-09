const DEFAULT_API_BASE_URL = 'http://localhost:5102/api'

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
