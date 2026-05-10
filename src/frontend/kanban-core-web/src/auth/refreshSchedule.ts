const ACCESS_TOKEN_REFRESH_SKEW_MS = 60_000
const ACCESS_TOKEN_REFRESH_MIN_DELAY_MS = 30_000
export const ACCESS_TOKEN_REFRESH_RETRY_MS = 30_000
export const ACCESS_TOKEN_REFRESH_MAX_RETRY_MS = 5 * 60_000
const MAX_REFRESH_TIMEOUT_MS = 2_147_483_647

export function getRefreshDelay(expiresAt: string) {
  const expiresAtMs = Date.parse(expiresAt)

  if (Number.isNaN(expiresAtMs)) {
    return ACCESS_TOKEN_REFRESH_MIN_DELAY_MS
  }

  return Math.min(
    Math.max(
      expiresAtMs - Date.now() - ACCESS_TOKEN_REFRESH_SKEW_MS,
      ACCESS_TOKEN_REFRESH_MIN_DELAY_MS,
    ),
    MAX_REFRESH_TIMEOUT_MS,
  )
}
