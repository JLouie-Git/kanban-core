import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react'
import { ApiError } from '../lib/api'
import {
  getMyProfile,
  login as loginRequest,
  register as registerRequest,
  type AuthResponse,
  type LoginCredentials,
  type RegisterCredentials,
} from './authApi'
import { AuthContext, type AuthContextValue, type AuthStatus } from './context'
import {
  clearAuthSession,
  isSessionExpired,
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

async function createSession(authResponse: AuthResponse) {
  const nextSession: AuthSession = {
    token: authResponse.token,
    expiresAt: authResponse.expiresAt,
    user: null,
  }

  saveAuthSession(nextSession)

  const profile = await getMyProfile()
  const authenticatedSession: AuthSession = {
    ...nextSession,
    user: {
      email: profile.email,
      userName: profile.userName,
      displayName: profile.displayName,
    },
  }

  saveAuthSession(authenticatedSession)

  return authenticatedSession
}

export function AuthProvider({ children }: AuthProviderProps) {
  const [session, setSession] = useState<AuthSession | null>(() => loadAuthSession())
  const [status, setStatus] = useState<AuthStatus>('checking')

  const clearSession = useCallback(() => {
    clearAuthSession()
    setSession(null)
    setStatus('unauthenticated')
  }, [])

  useEffect(() => {
    let isCurrent = true

    async function restoreSession() {
      const storedSession = loadAuthSession()

      if (!storedSession || isSessionExpired(storedSession)) {
        if (isCurrent) {
          clearSession()
        }

        return
      }

      try {
        const profile = await getMyProfile()
        const restoredSession: AuthSession = {
          ...storedSession,
          user: {
            email: profile.email,
            userName: profile.userName,
            displayName: profile.displayName,
          },
        }

        saveAuthSession(restoredSession)

        if (isCurrent) {
          setSession(restoredSession)
          setStatus('authenticated')
        }
      } catch {
        if (isCurrent) {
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
      const authenticatedSession = await createSession(authResponse)
      setSession(authenticatedSession)
      setStatus('authenticated')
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
      const authenticatedSession = await createSession(authResponse)
      setSession(authenticatedSession)
      setStatus('authenticated')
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
      logout: clearSession,
    }),
    [clearSession, login, register, session, status],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
