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

function toReadableAuthError(error: unknown, fallback: string) {
  if (error instanceof ApiError) {
    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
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

export function AuthProvider({ children }: AuthProviderProps) {
  const [session, setSession] = useState<AuthSession | null>(() => loadAuthSession())
  const [status, setStatus] = useState<AuthStatus>('checking')
  const authGeneration = useRef(0)

  const clearSession = useCallback(() => {
    authGeneration.current += 1
    clearAuthSession()
    setSession(null)
    setStatus('unauthenticated')
  }, [])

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
      clearSession()
      throw new Error(
        toReadableAuthError(error, 'Unable to sign in with those credentials.'),
        { cause: error },
      )
    }
  }, [clearSession])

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
      clearSession()
      throw new Error(
        toReadableAuthError(error, 'Unable to create that account.'),
        { cause: error },
      )
    }
  }, [clearSession])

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
