import { loadAuthSession } from '../auth/authStorage'
import { handleUnauthorized } from '../auth/authUnauthorized'
import { createApiClient } from '../lib/api'
import { env } from '../lib/env'
import { toPageResult, type PageResult, type PagedApiResponse } from '../lib/pagination'

export type AdminUserStatusFilter = 'all' | 'active' | 'inactive'

export type AdminUserStatistics = {
  totalUsers: number
  activeUsers: number
  deactivatedUsers: number
}

export type AdminHistoryRange = 'Last30Days' | 'CurrentYear' | 'Past5Years'

export type AdminUserRegistrationHistory = {
  range: AdminHistoryRange
  calculatedAtUtc: string
  periods: { periodStart: string; count: number }[]
}

export type AdminUser = {
  userId: string
  email: string | null
  userName: string | null
  displayName: string | null
  createdAt: string
  updatedAt: string
  deactivatedAt: string | null
  isActive: boolean
  ownedProjectCount: number
  activeOwnedProjectCount: number
  inactiveOwnedProjectCount: number
  activeMembershipCount: number
  inactiveMembershipCount: number
  deactivatedProjectsCount: number
}

export type AdminUsersPageResult = PageResult<AdminUser>

export type AdminUserLookup = {
  id: string
  displayName: string | null
  email: string | null
}

export type AdminUserLookupPageResult = PageResult<AdminUserLookup>

const adminApiClient = createApiClient({
  baseUrl: env.apiBaseUrl,
  tokenProvider: () => loadAuthSession()?.token,
  onUnauthorized: handleUnauthorized,
})

export function getAdminUserStatistics() {
  return adminApiClient.get<AdminUserStatistics>('/admin/users/statistics')
}

export function getAdminUserRegistrationHistory(range: AdminHistoryRange) {
  const query = new URLSearchParams({ range })
  return adminApiClient.get<AdminUserRegistrationHistory>(`/admin/users/registration-history?${query}`)
}

export async function getAdminUsers({
  page,
  pageSize,
  search,
  status,
}: {
  page: number
  pageSize: number
  search: string
  status: AdminUserStatusFilter
}) {
  const searchParams = new URLSearchParams({
    page: page.toString(),
    pageSize: pageSize.toString(),
    status,
  })

  const trimmedSearch = search.trim()
  if (trimmedSearch.length > 0) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await adminApiClient.get<PagedApiResponse<AdminUser>>(
    `/admin/users?${searchParams}`,
  )

  return toPageResult(response)
}

export async function getAdminUserLookup({
  page,
  pageSize,
  search,
}: {
  page: number
  pageSize: number
  search: string
}) {
  const searchParams = new URLSearchParams({
    page: page.toString(),
    pageSize: pageSize.toString(),
  })

  const trimmedSearch = search.trim()
  if (trimmedSearch.length > 0) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await adminApiClient.get<PagedApiResponse<AdminUserLookup>>(
    `/admin/users/lookup?${searchParams}`,
  )

  return toPageResult(response)
}

export function getAdminUser(userId: string) {
  return adminApiClient.get<AdminUser>(`/admin/users/${encodeURIComponent(userId)}`)
}

export function deactivateAdminUser(userId: string) {
  return adminApiClient.delete<void>(`/admin/users/${encodeURIComponent(userId)}`)
}

export function reactivateAdminUser(userId: string) {
  return adminApiClient.patch<void>(`/admin/users/${encodeURIComponent(userId)}/reactivate`, null)
}
