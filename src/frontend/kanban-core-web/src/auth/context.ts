import { createContext } from 'react'
import type { LoginCredentials, RegisterCredentials } from './authApi'
import type { AuthSession, AuthUser } from './authStorage'

export type AuthStatus = 'checking' | 'authenticated' | 'unauthenticated'

export type AuthContextValue = {
  status: AuthStatus
  session: AuthSession | null
  user: AuthUser | null
  login: (credentials: LoginCredentials) => Promise<void>
  register: (credentials: RegisterCredentials) => Promise<void>
  logout: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)
