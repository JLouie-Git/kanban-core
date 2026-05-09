export const AUTH_SESSION_STORAGE_KEY = 'kanban-core-auth-session'

export type AuthUser = {
  email: string | null
  userName: string | null
  displayName: string | null
}

export type AuthSession = {
  token: string
  expiresAt: string
  user: AuthUser | null
}

function isAuthSession(value: unknown): value is AuthSession {
  if (!value || typeof value !== 'object') {
    return false
  }

  return (
    'token' in value &&
    typeof value.token === 'string' &&
    value.token.length > 0 &&
    'expiresAt' in value &&
    typeof value.expiresAt === 'string'
  )
}

export function loadAuthSession(): AuthSession | null {
  const storedSession = localStorage.getItem(AUTH_SESSION_STORAGE_KEY)

  if (!storedSession) {
    return null
  }

  try {
    const session = JSON.parse(storedSession) as unknown

    return isAuthSession(session) ? session : null
  } catch {
    return null
  }
}

export function saveAuthSession(session: AuthSession) {
  localStorage.setItem(AUTH_SESSION_STORAGE_KEY, JSON.stringify(session))
}

export function clearAuthSession() {
  localStorage.removeItem(AUTH_SESSION_STORAGE_KEY)
}

export function isSessionExpired(session: Pick<AuthSession, 'expiresAt'>) {
  const expiresAt = Date.parse(session.expiresAt)

  return Number.isNaN(expiresAt) || expiresAt <= Date.now()
}
