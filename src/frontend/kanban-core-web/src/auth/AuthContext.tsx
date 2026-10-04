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
  blockAuthenticationUntilCurrentRefreshSettles,
  getMyProfile,
  login as loginRequest,
  logout as logoutRequest,
  refresh as refreshRequest,
  register as registerRequest,
  SupersededAuthenticationError,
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
import { advanceLoginRevision, getLoginRevision, subscribeToPasswordChangeSignOut } from './authSessionEvents'
import {
  isUnauthorizedForCurrentSession,
  subscribeToUnauthorized,
} from './authUnauthorized'
import {
  ACCESS_TOKEN_REFRESH_MAX_RETRY_MS,
  ACCESS_TOKEN_REFRESH_RETRY_MS,
  getRefreshDelay,
} from './refreshSchedule'
import { getSessionUserId, sessionHasRole } from './roles'

type AuthProviderProps = {
  children: ReactNode
}

function toReadableAuthError(error: unknown, fallback: string) {
  if (error instanceof ApiError) {
    return fallback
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
  const [session, setSessionState] = useState<AuthSession | null>(() => loadAuthSession())
  const [profile, setProfileState] = useState<ProfileResponse | null>(null)
  const [isProfileLoading, setIsProfileLoading] = useState(false)
  const [status, setStatus] = useState<AuthStatus>('checking')
  const [sessionGeneration, setSessionGeneration] = useState(0)
  const sessionRef = useRef<AuthSession | null>(session)
  const authGeneration = useRef(sessionGeneration)
  const loginRevision = useRef(getLoginRevision())
  const pendingLogout = useRef<Promise<void> | null>(null)
  const getSessionGeneration = useCallback(() => authGeneration.current, [])

  const advanceAuthGeneration = useCallback(() => {
    const nextGeneration = authGeneration.current + 1
    authGeneration.current = nextGeneration
    setSessionGeneration(nextGeneration)
    return nextGeneration
  }, [])

  const setSession = useCallback((nextSession: AuthSession | null) => {
    sessionRef.current = nextSession
    setSessionState(nextSession)
  }, [])

  const clearSessionState = useCallback((invalidatePendingAuth: boolean) => {
    if (invalidatePendingAuth) {
      advanceAuthGeneration()
    }

    clearAuthSession()
    setSession(null)
    setProfileState(null)
    setIsProfileLoading(false)
    setStatus('unauthenticated')
  }, [advanceAuthGeneration, setSession])

  const clearSession = useCallback(() => {
    clearSessionState(true)
  }, [clearSessionState])

  const clearLocalSession = useCallback(() => {
    blockAuthenticationUntilCurrentRefreshSettles()
    clearSession()
  }, [clearSession])

  const clearFormAuthFailure = useCallback(() => {
    clearSessionState(false)
  }, [clearSessionState])

  const applyProfileToAuthenticatedSession = useCallback((
    sessionGeneration: number,
    profile: ProfileResponse | null,
  ) => {
    const currentSession = sessionRef.current

    if (
      !profile ||
      !currentSession ||
      authGeneration.current !== sessionGeneration
    ) {
      return false
    }

    const nextSession = persistAuthenticatedSession({
      ...currentSession,
      user: toAuthUser(profile),
    })

    sessionRef.current = nextSession
    setProfileState(profile)
    setSessionState(nextSession)
    return true
  }, [])

  const setProfile = useCallback((profile: ProfileResponse, sessionGeneration: number) =>
    applyProfileToAuthenticatedSession(sessionGeneration, profile),
  [applyProfileToAuthenticatedSession])

  const cleanupRefreshCookie = useCallback(async () => {
    const previousLogout = pendingLogout.current
    const cleanup = (async () => {
      await previousLogout?.catch(() => undefined)
      await logoutRequest()
    })()
    pendingLogout.current = cleanup

    try {
      await cleanup
    } finally {
      if (pendingLogout.current === cleanup) {
        pendingLogout.current = null
      }
    }
  }, [])

  const logout = useCallback(async () => {
    clearSession()
    await cleanupRefreshCookie()
  }, [cleanupRefreshCookie, clearSession])

  const waitForPendingLogout = useCallback(async () => {
    await pendingLogout.current?.catch(() => undefined)
  }, [])

  useEffect(() => subscribeToUnauthorized((issuedToken) => {
    if (isUnauthorizedForCurrentSession(issuedToken, sessionRef.current?.token)) {
      clearSession()
    }
  }), [clearSession])

  useEffect(
    () => subscribeToPasswordChangeSignOut(throughLoginRevision => {
      if (throughLoginRevision === undefined || loginRevision.current <= throughLoginRevision)
        clearLocalSession()
    }),
    [clearLocalSession],
  )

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
          applyProfileToAuthenticatedSession(restoreGeneration, restoredProfile)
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
  }, [applyProfileToAuthenticatedSession, clearSession, setSession])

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

        const refreshedSession = createTokenSession(refreshedAuth)
        const currentUserId = getSessionUserId(sessionRef.current ?? currentSession)
        const refreshedUserId = getSessionUserId(refreshedSession)

        if (
          currentUserId !== null &&
          refreshedUserId !== null &&
          currentUserId !== refreshedUserId
        ) {
          const nextSessionGeneration = advanceAuthGeneration()
          loginRevision.current = advanceLoginRevision()
          setProfileState(null)
          setIsProfileLoading(true)
          setSession(persistAuthenticatedSession(refreshedSession))
          setStatus('authenticated')

          try {
            applyProfileToAuthenticatedSession(
              nextSessionGeneration,
              await loadProfile(),
            )
          } finally {
            if (authGeneration.current === nextSessionGeneration) {
              setIsProfileLoading(false)
            }
          }
          return
        }

        setSession(persistAuthenticatedSession({
          ...refreshedSession,
          user: sessionRef.current?.user ?? currentSession.user,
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
  }, [
    advanceAuthGeneration,
    applyProfileToAuthenticatedSession,
    clearSession,
    session,
    setSession,
    status,
  ])

  const login = useCallback(async (credentials: LoginCredentials) => {
    let requestGeneration: number | null = null

    try {
      await waitForPendingLogout()
      requestGeneration = authGeneration.current
      const authResponse = await loginRequest(
        credentials,
        () => authGeneration.current === requestGeneration,
      )

      const tokenSession = persistAuthenticatedSession(createTokenSession(authResponse))
      loginRevision.current = advanceLoginRevision()
      const nextSessionGeneration = advanceAuthGeneration()
      setSession(tokenSession)
      setStatus('authenticated')

      setIsProfileLoading(true)
      try {
        applyProfileToAuthenticatedSession(nextSessionGeneration, await loadProfile())
      } finally {
        setIsProfileLoading(false)
      }
    } catch (error) {
      if (requestGeneration === null || authGeneration.current === requestGeneration) {
        clearFormAuthFailure()
      }

      if (error instanceof SupersededAuthenticationError) {
        throw error
      }

      throw new Error(
        toReadableAuthError(error, 'Unable to sign in with those credentials.'),
        { cause: error },
      )
    }
  }, [
    advanceAuthGeneration,
    applyProfileToAuthenticatedSession,
    clearFormAuthFailure,
    setSession,
    waitForPendingLogout,
  ])

  const register = useCallback(async (credentials: RegisterCredentials) => {
    let requestGeneration: number | null = null

    try {
      await waitForPendingLogout()
      requestGeneration = authGeneration.current
      const authResponse = await registerRequest(
        credentials,
        () => authGeneration.current === requestGeneration,
      )

      const tokenSession = persistAuthenticatedSession(createTokenSession(authResponse))
      loginRevision.current = advanceLoginRevision()
      const nextSessionGeneration = advanceAuthGeneration()
      setSession(tokenSession)
      setStatus('authenticated')

      setIsProfileLoading(true)
      try {
        applyProfileToAuthenticatedSession(nextSessionGeneration, await loadProfile())
      } finally {
        setIsProfileLoading(false)
      }
    } catch (error) {
      if (requestGeneration === null || authGeneration.current === requestGeneration) {
        clearFormAuthFailure()
      }

      if (error instanceof SupersededAuthenticationError) {
        throw error
      }

      throw new Error(
        toReadableAuthError(error, 'Unable to create that account.'),
        { cause: error },
      )
    }
  }, [
    advanceAuthGeneration,
    applyProfileToAuthenticatedSession,
    clearFormAuthFailure,
    setSession,
    waitForPendingLogout,
  ])

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      session,
      sessionGeneration,
      getSessionGeneration,
      user: session?.user ?? null,
      isAdmin: sessionHasRole(session, 'Admin'),
      profile,
      isProfileLoading,
      login,
      register,
      setProfile,
      clearLocalSession,
      logout,
    }),
    [
      isProfileLoading,
      clearLocalSession,
      login,
      logout,
      profile,
      register,
      session,
      sessionGeneration,
      getSessionGeneration,
      setProfile,
      status,
    ],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
