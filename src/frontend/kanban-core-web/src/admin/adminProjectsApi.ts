import { loadAuthSession } from '../auth/authStorage'
import { handleUnauthorized } from '../auth/authUnauthorized'
import { createApiClient } from '../lib/api'
import { env } from '../lib/env'
import { toPageResult, type PageResult, type PagedApiResponse } from '../lib/pagination'
import type { ProjectMember, ProjectMemberStatusFilter } from '../projects/projectMembersApi'
import type { AdminHistory, AdminHistoryRange } from './adminHistory'

export type AdminProject = {
  projectId: string
  projectName: string
  description: string
  ownerId: string
  ownerEmail: string | null
  ownerUserName: string | null
  ownerDisplayName: string | null
  isActive: boolean
  ownerIsActive: boolean | null
  startDate: string | null
  endDate: string | null
  createdAt: string
  updatedAt: string
  deactivatedAt: string | null
  boardCount: number
  memberCount: number
  activeMemberCount: number
}

export type AdminProjectStatusFilter = 'all' | 'active' | 'inactive'
export type AdminProjectStatistics = {
  totalProjects: number
  activeProjects: number
  inactiveProjects: number
}

export type AdminProjectsPageResult = PageResult<AdminProject>
export type AdminProjectMembersPageResult = PageResult<ProjectMember>

export type AdminProjectLookup = {
  id: string
  name: string
}

export type AdminProjectLookupPageResult = PageResult<AdminProjectLookup>

const adminApiClient = createApiClient({
  baseUrl: env.apiBaseUrl,
  tokenProvider: () => loadAuthSession()?.token,
  onUnauthorized: handleUnauthorized,
})

export function getAdminProjectStatistics() {
  return adminApiClient.get<AdminProjectStatistics>('/admin/projects/statistics')
}

export function getAdminProjectCreationHistory(range: AdminHistoryRange) {
  const query = new URLSearchParams({ range })
  return adminApiClient.get<AdminHistory>(`/admin/projects/creation-history?${query}`)
}

export async function getAdminProjects({
  page,
  pageSize,
  search,
  status,
  ownerId,
}: {
  page: number
  pageSize: number
  search: string
  status: AdminProjectStatusFilter
  ownerId?: string | null
}) {
  const searchParams = new URLSearchParams({
    page: page.toString(),
    pageSize: pageSize.toString(),
    status,
  })
  const trimmedSearch = search.trim()

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const trimmedOwnerId = ownerId?.trim()
  if (trimmedOwnerId) {
    searchParams.set('ownerId', trimmedOwnerId)
  }

  const response = await adminApiClient.get<PagedApiResponse<AdminProject>>(
    `/admin/projects?${searchParams}`,
  )

  return toPageResult(response)
}

export async function getAdminProjectLookup({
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

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await adminApiClient.get<PagedApiResponse<AdminProjectLookup>>(
    `/admin/projects/lookup?${searchParams}`,
  )

  return toPageResult(response)
}

export function getAdminProject(projectId: string) {
  return adminApiClient.get<AdminProject>(`/admin/projects/${projectId}`)
}

export async function getAdminProjectMembers(
  projectId: string,
  page: number,
  pageSize: number,
  search: string,
  status: ProjectMemberStatusFilter,
) {
  const searchParams = new URLSearchParams({
    page: page.toString(),
    pageSize: pageSize.toString(),
    status,
  })
  const trimmedSearch = search.trim()

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await adminApiClient.get<PagedApiResponse<ProjectMember>>(
    `/admin/projects/${projectId}/members?${searchParams}`,
  )

  return toPageResult(response)
}

export function transferAdminProjectOwnership(projectId: string, userId: string) {
  return adminApiClient.patch<void>(
    `/admin/projects/${projectId}/${encodeURIComponent(userId)}/ownership`,
    null,
  )
}
