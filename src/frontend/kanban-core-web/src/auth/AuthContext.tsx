import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react'
import { ApiError } from '../lib/api'
import {
  getMyProfile,
  login as loginRequest,
  logout as logoutRequest,
  refresh as refreshRequest,
  register as registerRequest,
  type AuthResponse,
  type LoginCredentials,
  type RegisterCredentials,
} from './authApi'
import { AuthContext, type AuthContextValue, type AuthStatus } from './context'
import {
  clearAuthSession,
  loadAuthSession,
  saveAuthSession,
  type AuthSession,
} from './authStorage'

type AuthProviderProps = {
  children: ReactNode
}

const ACCESS_TOKEN_REFRESH_SKEW_MS = 60_000
const ACCESS_TOKEN_REFRESH_MIN_DELAY_MS = 30_000
const ACCESS_TOKEN_REFRESH_RETRY_MS = 30_000
const ACCESS_TOKEN_REFRESH_MAX_RETRY_MS = 5 * 60_000
const MAX_REFRESH_TIMEOUT_MS = 2_147_483_647

function toReadableAuthError(error: unknown, fallback: string) {
  if (error instanceof ApiError) {
    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function isDefinitiveAuthFailure(error: unknown) {
  return error instanceof ApiError && (error.status === 401 || error.status === 403)
}

function createTokenSession(authResponse: AuthResponse): AuthSession {
  return {
    token: authResponse.token,
    expiresAt: authResponse.expiresAt,
    user: null,
  }
}

async function loadProfile(session: AuthSession): Promise<AuthSession> {
  try {
    const profile = await getMyProfile()
    return {
      ...session,
      user: {
        email: profile.email,
        userName: profile.userName,
        displayName: profile.displayName,
      },
    }
  } catch {
    return session
  }
}

function persistAuthenticatedSession(session: AuthSession) {
  saveAuthSession(session)
  return session
}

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

export function AuthProvider({ children }: AuthProviderProps) {
  const [session, setSession] = useState<AuthSession | null>(() => loadAuthSession())
  const [status, setStatus] = useState<AuthStatus>('checking')
  const authGeneration = useRef(0)

  const clearSessionState = useCallback((invalidatePendingAuth: boolean) => {
    if (invalidatePendingAuth) {
      authGeneration.current += 1
    }

    clearAuthSession()
    setSession(null)
    setStatus('unauthenticated')
  }, [])

  const clearSession = useCallback(() => {
    clearSessionState(true)
  }, [clearSessionState])

  const clearFormAuthFailure = useCallback(() => {
    clearSessionState(false)
  }, [clearSessionState])

  const logout = useCallback(async () => {
    try {
      await logoutRequest()
    } finally {
      clearSession()
    }
  }, [clearSession])

  useEffect(() => {
    let isCurrent = true
    const restoreGeneration = authGeneration.current
    const isRestoreCurrent = () =>
      isCurrent && authGeneration.current === restoreGeneration

    async function restoreSession() {
      try {
        const refreshedAuth = await refreshRequest()

        if (!isRestoreCurrent()) {
          return
        }

        const tokenSession = persistAuthenticatedSession(
          createTokenSession(refreshedAuth),
        )

        setSession(tokenSession)
        setStatus('authenticated')

        const profiledSession = await loadProfile(tokenSession)

        if (!isRestoreCurrent()) {
          return
        }

        const restoredSession = persistAuthenticatedSession(profiledSession)

        setSession(restoredSession)
      } catch {
        if (isRestoreCurrent()) {
          clearSession()
        }
      }
    }

    void restoreSession()

    return () => {
      isCurrent = false
    }
  }, [clearSession])

  useEffect(() => {
    if (status !== 'authenticated' || !session) {
      return
    }

    let isCurrent = true
    const refreshGeneration = authGeneration.current
    const currentSession = session
    const refreshDelay = getRefreshDelay(currentSession.expiresAt)
    let retryAttempt = 0
    let refreshTimer: number | undefined

    const isRefreshCurrent = () =>
      isCurrent && authGeneration.current === refreshGeneration

    function scheduleRefresh(delay: number) {
      refreshTimer = window.setTimeout(() => {
        void refreshAccessToken()
      }, delay)
    }

    function scheduleRetry() {
      const retryDelay = Math.min(
        ACCESS_TOKEN_REFRESH_RETRY_MS * 2 ** retryAttempt,
        ACCESS_TOKEN_REFRESH_MAX_RETRY_MS,
      )
      retryAttempt += 1
      scheduleRefresh(retryDelay)
    }

    async function refreshAccessToken() {
      try {
        const refreshedAuth = await refreshRequest()

        if (!isRefreshCurrent()) {
          return
        }

        const refreshedSession = persistAuthenticatedSession({
          ...createTokenSession(refreshedAuth),
          user: currentSession.user,
        })

        setSession(refreshedSession)
        setStatus('authenticated')
      } catch (error) {
        if (!isRefreshCurrent()) {
          return
        }

        if (isDefinitiveAuthFailure(error)) {
          clearSession()
          return
        }

        scheduleRetry()
      }
    }

    scheduleRefresh(refreshDelay)

    return () => {
      isCurrent = false
      if (refreshTimer !== undefined) {
        window.clearTimeout(refreshTimer)
      }
    }
  }, [clearSession, session, status])

  const login = useCallback(async (credentials: LoginCredentials) => {
    try {
      const authResponse = await loginRequest(credentials)
      const tokenSession = persistAuthenticatedSession(createTokenSession(authResponse))
      authGeneration.current += 1
      setSession(tokenSession)
      setStatus('authenticated')

      const authenticatedSession = persistAuthenticatedSession(
        await loadProfile(tokenSession),
      )
      setSession(authenticatedSession)
    } catch (error) {
      clearFormAuthFailure()
      throw new Error(
        toReadableAuthError(error, 'Unable to sign in with those credentials.'),
        { cause: error },
      )
    }
  }, [clearFormAuthFailure])

  const register = useCallback(async (credentials: RegisterCredentials) => {
    try {
      const authResponse = await registerRequest(credentials)
      const tokenSession = persistAuthenticatedSession(createTokenSession(authResponse))
      authGeneration.current += 1
      setSession(tokenSession)
      setStatus('authenticated')

      const authenticatedSession = persistAuthenticatedSession(
        await loadProfile(tokenSession),
      )
      setSession(authenticatedSession)
    } catch (error) {
      clearFormAuthFailure()
      throw new Error(
        toReadableAuthError(error, 'Unable to create that account.'),
        { cause: error },
      )
    }
  }, [clearFormAuthFailure])

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      session,
      user: session?.user ?? null,
      login,
      register,
      logout,
    }),
    [login, logout, register, session, status],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
