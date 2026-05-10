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
  type ProfileResponse,
  type RegisterCredentials,
} from './authApi'
import { AuthContext, type AuthContextValue, type AuthStatus } from './context'
import {
  clearAuthSession,
  loadAuthSession,
  saveAuthSession,
  type AuthUser,
  type AuthSession,
} from './authStorage'
import {
  ACCESS_TOKEN_REFRESH_MAX_RETRY_MS,
  ACCESS_TOKEN_REFRESH_RETRY_MS,
  getRefreshDelay,
} from './refreshSchedule'

type AuthProviderProps = {
  children: ReactNode
}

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

async function loadProfile(): Promise<ProfileResponse | null> {
  try {
    return await getMyProfile()
  } catch {
    return null
  }
}

function toAuthUser(profile: ProfileResponse): AuthUser {
  return {
    email: profile.email,
    userName: profile.userName,
    displayName: profile.displayName,
  }
}

function persistAuthenticatedSession(session: AuthSession) {
  saveAuthSession(session)
  return session
}

export function AuthProvider({ children }: AuthProviderProps) {
  const [session, setSession] = useState<AuthSession | null>(() => loadAuthSession())
  const [profile, setProfileState] = useState<ProfileResponse | null>(null)
  const [isProfileLoading, setIsProfileLoading] = useState(false)
  const [status, setStatus] = useState<AuthStatus>('checking')
  const authGeneration = useRef(0)

  const clearSessionState = useCallback((invalidatePendingAuth: boolean) => {
    if (invalidatePendingAuth) {
      authGeneration.current += 1
    }

    clearAuthSession()
    setSession(null)
    setProfileState(null)
    setIsProfileLoading(false)
    setStatus('unauthenticated')
  }, [])

  const clearSession = useCallback(() => {
    clearSessionState(true)
  }, [clearSessionState])

  const clearFormAuthFailure = useCallback(() => {
    clearSessionState(false)
  }, [clearSessionState])

  const applyProfileToSession = useCallback((token: string, user: AuthUser | null) => {
    if (!user) {
      return
    }

    setSession(currentSession => {
      if (!currentSession || currentSession.token !== token) {
        return currentSession
      }

      return persistAuthenticatedSession({
        ...currentSession,
        user,
      })
    })
  }, [])

  const setUser = useCallback((user: AuthUser) => {
    setSession(currentSession => {
      if (!currentSession) {
        return currentSession
      }

      return persistAuthenticatedSession({
        ...currentSession,
        user,
      })
    })
  }, [])

  const setProfile = useCallback((profile: ProfileResponse) => {
    setProfileState(profile)
    setUser(toAuthUser(profile))
  }, [setUser])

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

        setIsProfileLoading(true)
        const restoredProfile = await loadProfile()

        if (!isRestoreCurrent()) {
          return
        }

        setIsProfileLoading(false)

        if (restoredProfile) {
          setProfileState(restoredProfile)
          applyProfileToSession(tokenSession.token, toAuthUser(restoredProfile))
        }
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
  }, [applyProfileToSession, clearSession])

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

        setSession(latestSession => persistAuthenticatedSession({
          ...createTokenSession(refreshedAuth),
          user: latestSession?.user ?? currentSession.user,
        }))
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

      setIsProfileLoading(true)
      try {
        const profile = await loadProfile()
        if (profile) {
          setProfileState(profile)
          applyProfileToSession(tokenSession.token, toAuthUser(profile))
        }
      } finally {
        setIsProfileLoading(false)
      }
    } catch (error) {
      clearFormAuthFailure()
      throw new Error(
        toReadableAuthError(error, 'Unable to sign in with those credentials.'),
        { cause: error },
      )
    }
  }, [applyProfileToSession, clearFormAuthFailure])

  const register = useCallback(async (credentials: RegisterCredentials) => {
    try {
      const authResponse = await registerRequest(credentials)
      const tokenSession = persistAuthenticatedSession(createTokenSession(authResponse))
      authGeneration.current += 1
      setSession(tokenSession)
      setStatus('authenticated')

      setIsProfileLoading(true)
      try {
        const profile = await loadProfile()
        if (profile) {
          setProfileState(profile)
          applyProfileToSession(tokenSession.token, toAuthUser(profile))
        }
      } finally {
        setIsProfileLoading(false)
      }
    } catch (error) {
      clearFormAuthFailure()
      throw new Error(
        toReadableAuthError(error, 'Unable to create that account.'),
        { cause: error },
      )
    }
  }, [applyProfileToSession, clearFormAuthFailure])

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      session,
      user: session?.user ?? null,
      profile,
      isProfileLoading,
      login,
      register,
      setProfile,
      logout,
    }),
    [isProfileLoading, login, logout, profile, register, session, setProfile, status],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
