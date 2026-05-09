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

let memorySession: AuthSession | null = null

export function loadAuthSession(): AuthSession | null {
  return memorySession
}

export function saveAuthSession(session: AuthSession) {
  memorySession = session
}

export function clearAuthSession() {
  memorySession = null
}

export function isSessionExpired(session: Pick<AuthSession, 'expiresAt'>) {
  const expiresAt = Date.parse(session.expiresAt)

  return Number.isNaN(expiresAt) || expiresAt <= Date.now()
}
