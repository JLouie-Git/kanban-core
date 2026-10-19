import { createApiClient } from '../lib/api'
import { env } from '../lib/env'
import { loadAuthSession, type AuthUser } from './authStorage'
import { handleUnauthorized } from './authUnauthorized'

export type LoginCredentials = {
  identifier: string
  password: string
}

export type RegisterCredentials = {
  registrationId: string
  username: string
  password: string
}

export type AuthResponse = {
  token: string
  expiresAt: string
}

export type ProfileResponse = AuthUser & {
  emailConfirmed: boolean
  phoneNumber: string | null
  concurrencyStamp: string | null
  createdAt: string
  updatedAt: string
}

export type UpdateProfileRequest = {
  userName: string
  displayName: string
  phoneNumber: string
  concurrencyStamp: string
}

export type ChangePasswordRequest = {
  currentPassword: string
  newPassword: string
}

export class SupersededAuthenticationError extends Error {}

const authApiClient = createApiClient({
  baseUrl: env.apiBaseUrl,
  tokenProvider: () => loadAuthSession()?.token,
  onUnauthorized: (path, issuedToken) => {
    if (path !== '/auth/login' && path !== '/auth/register') {
      handleUnauthorized(path, issuedToken)
    }
  },
})

let refreshInFlight: Promise<AuthResponse> | null = null
let refreshBeforeNextAuthentication: Promise<AuthResponse> | null = null
const REFRESH_TOKEN_COOKIE_LOCK = 'kanban-core-refresh-token-rotation'

function rotateRefreshToken() {
  return authApiClient.post<AuthResponse>('/auth/refresh', undefined, {
    credentials: 'include',
  })
}

function coordinateRefreshCookieMutation<T>(operation: () => Promise<T>) {
  if (typeof navigator === 'undefined' || !navigator.locks) {
    return operation()
  }

  return navigator.locks.request(
    REFRESH_TOKEN_COOKIE_LOCK,
    operation,
  )
}

function clearRefreshCookie() {
  return authApiClient.post<void>('/auth/logout', undefined, {
    credentials: 'include',
  })
}

async function acceptAuthenticationResponse(
  response: AuthResponse,
  isAuthenticationCurrent: () => boolean,
  canceledMessage: string,
) {
  if (isAuthenticationCurrent()) {
    return response
  }

  await clearRefreshCookie().catch(() => undefined)
  throw new SupersededAuthenticationError(canceledMessage)
}

async function waitForRefreshBeforeAuthentication(pendingRefresh: Promise<AuthResponse>) {
  await pendingRefresh.catch(() => undefined)
  if (refreshBeforeNextAuthentication === pendingRefresh) {
    refreshBeforeNextAuthentication = null
  }
}

export async function login(
  credentials: LoginCredentials,
  isAuthenticationCurrent: () => boolean = () => true,
) {
  const pendingRefresh = refreshBeforeNextAuthentication
  if (pendingRefresh) {
    await waitForRefreshBeforeAuthentication(pendingRefresh)
  }

  return coordinateRefreshCookieMutation(async () => {
    const response = await authApiClient.post<AuthResponse>('/auth/login', {
      identifier: credentials.identifier,
      password: credentials.password,
    }, { credentials: 'include' })

    return acceptAuthenticationResponse(
      response,
      isAuthenticationCurrent,
      'Sign-in was canceled because your session changed. Please try again.',
    )
  })
}

export type RegistrationStatus = {
  registrationId: string
  otpExpiresAt: string
  expiresAt: string
}

export function startRegistration(email: string) {
  return authApiClient.post<RegistrationStatus>('/auth/register', { email }, { credentials: 'include' })
}

export function verifyRegistration(registrationId: string, otp: string) {
  return authApiClient.post<void>(`/auth/register/${registrationId}/verify`, { otp }, { credentials: 'include' })
}

export function resendRegistration(registrationId: string) {
  return authApiClient.post<RegistrationStatus>(`/auth/register/${registrationId}/resend`, undefined, { credentials: 'include' })
}

export function register(credentials: RegisterCredentials) {
  return authApiClient.post<void>(`/auth/register/${credentials.registrationId}/complete`, {
    username: credentials.username,
    password: credentials.password,
  }, { credentials: 'include' })
}

export async function getMyProfile() {
  return authApiClient.get<ProfileResponse>('/me')
}

export async function requestMyEmailVerification() {
  return authApiClient.post<{ message: string }>('/me/email-verification')
}

export type ConfirmEmailRequest = {
  userId: string
  token: string
}

export async function confirmEmail(request: ConfirmEmailRequest) {
  return authApiClient.post<void>('/auth/confirm-email', request)
}

export async function forgotPassword(email: string) {
  return authApiClient.post<{ message: string }>('/auth/forgot-password', { email })
}

export async function resetPassword(request: ConfirmEmailRequest & { newPassword: string }) {
  return authApiClient.post<void>('/auth/reset-password', request)
}

export async function updateMyProfile(profile: UpdateProfileRequest) {
  return authApiClient.put<void>('/me', profile)
}

export type ChangeEmailRequest = {
  email: string
  currentPassword: string
  concurrencyStamp: string
}

export async function changeMyEmail(request: ChangeEmailRequest) {
  return authApiClient.post<void>('/me/change-email', request)
}

export async function changeMyPassword(request: ChangePasswordRequest) {
  return authApiClient.post<void>('/me/change-password', request)
}

export async function refresh() {
  refreshInFlight ??= coordinateRefreshCookieMutation(rotateRefreshToken).finally(() => {
    refreshInFlight = null
  })

  return refreshInFlight
}

export function blockAuthenticationUntilCurrentRefreshSettles() {
  refreshBeforeNextAuthentication = refreshInFlight
}

export async function logout() {
  return coordinateRefreshCookieMutation(clearRefreshCookie)
}
