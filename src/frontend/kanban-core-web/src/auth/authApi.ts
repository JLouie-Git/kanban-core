import { createApiClient } from '../lib/api'
import { env } from '../lib/env'
import { clearAuthSession, loadAuthSession, type AuthUser } from './authStorage'

export type LoginCredentials = {
  identifier: string
  password: string
}

export type RegisterCredentials = {
  email: string
  username: string
  password: string
}

export type AuthResponse = {
  token: string
  expiresAt: string
}

export type ProfileResponse = AuthUser & {
  phoneNumber: string | null
  concurrencyStamp: string | null
  createdAt: string
  updatedAt: string
}

const authApiClient = createApiClient({
  baseUrl: env.apiRootUrl,
  tokenProvider: () => loadAuthSession()?.token,
  onUnauthorized: clearAuthSession,
})

export async function login(credentials: LoginCredentials) {
  return authApiClient.post<AuthResponse>('/auth/login', {
    identifier: credentials.identifier,
    password: credentials.password,
  }, { credentials: 'include' })
}

export async function register(credentials: RegisterCredentials) {
  return authApiClient.post<AuthResponse>('/auth/register', {
    email: credentials.email,
    username: credentials.username,
    password: credentials.password,
  }, { credentials: 'include' })
}

export async function getMyProfile() {
  return authApiClient.get<ProfileResponse>('/me')
}

export async function refresh() {
  return authApiClient.post<AuthResponse>('/auth/refresh', undefined, {
    credentials: 'include',
  })
}

export async function logout() {
  return authApiClient.post<void>('/auth/logout', undefined, {
    credentials: 'include',
  })
}
