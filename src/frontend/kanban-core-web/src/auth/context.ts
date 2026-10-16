import { createContext } from 'react'
import type { LoginCredentials, ProfileResponse, RegisterCredentials } from './authApi'
import type { AuthSession, AuthUser } from './authStorage'

export type AuthStatus = 'checking' | 'authenticated' | 'unauthenticated'

export type AuthContextValue = {
  status: AuthStatus
  session: AuthSession | null
  sessionGeneration: number
  getSessionGeneration: () => number
  user: AuthUser | null
  isAdmin: boolean
  profile: ProfileResponse | null
  isProfileLoading: boolean
  login: (credentials: LoginCredentials) => Promise<void>
  register: (credentials: RegisterCredentials) => Promise<void>
  setProfile: (profile: ProfileResponse, sessionGeneration: number) => boolean
  clearLocalSession: () => void
  logout: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)
