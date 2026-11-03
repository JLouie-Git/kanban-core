import { apiClient } from '../lib/api'
import { toPageResult, type PageResult, type PagedApiResponse } from '../lib/pagination'

export type ProjectMember = {
  userId: string
  displayName: string | null
  userName: string
  email: string
  projectRole: string
  joinedAt: string
  leftAt: string | null
  isActive: boolean
}

export type ProjectMembersPage = PageResult<ProjectMember>
export type ProjectMemberStatusFilter = 'all' | 'active' | 'inactive'

type PagedProjectMembersResponse = PagedApiResponse<ProjectMember>

export type AvailableProjectUser = {
  id: string
  displayName: string | null
  userName?: string | null
  email: string
}

export type AvailableProjectUsersPage = PageResult<AvailableProjectUser>

type PagedAvailableProjectUsersResponse = PagedApiResponse<AvailableProjectUser>

export type AddProjectMemberStatus =
  | 'Added'
  | 'AlreadyMember'
  | 'ReactivateRequired'
  | 'NotFound'
  | 'ProjectLimitReached'
  | 'Invalid'
  | 'Inactive'
  | 'CannotAddOwner'
  | 'Conflict'

export type AddProjectMemberResult = {
  userId: string
  status: AddProjectMemberStatus
}

export type AddProjectMembersResponse = {
  results: AddProjectMemberResult[]
}

export async function getProjectMembers(
  projectId: string,
  page = 1,
  pageSize = 20,
  search = '',
  status: ProjectMemberStatusFilter = 'all',
) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    status,
  })
  const trimmedSearch = search.trim()

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await apiClient.get<PagedProjectMembersResponse>(
    `/projects/${projectId}/members?${searchParams}`,
  )

  return toPageResult(response)
}

export async function getAvailableProjectUsers(
  projectId: string,
  search: string,
  page = 1,
  pageSize = 10,
) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const trimmedSearch = search.trim()

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await apiClient.get<PagedAvailableProjectUsersResponse>(
    `/projects/${projectId}/members/available-users?${searchParams}`,
  )

  return toPageResult(response)
}

export async function addProjectMember(projectId: string, userId: string) {
  return apiClient.post<void>(`/projects/${projectId}/members`, {
    newMemberId: userId,
  })
}

export async function addProjectMembersBulk(projectId: string, userIds: string[]) {
  return apiClient.post<AddProjectMembersResponse>(`/projects/${projectId}/members/bulk`, {
    userIds,
  })
}

export async function removeProjectMember(projectId: string, userId: string) {
  return apiClient.delete<void>(
    `/projects/${projectId}/members/${encodeURIComponent(userId)}`,
  )
}

export async function reactivateProjectMember(projectId: string, userId: string) {
  return apiClient.patch<void>(
    `/projects/${projectId}/members/${encodeURIComponent(userId)}/reactivate`,
  )
}

export async function getProjectOwnerTransferCandidates(
  projectId: string,
  page = 1,
  pageSize = 20,
  search = '',
) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const trimmedSearch = search.trim()

  if (trimmedSearch) {
    searchParams.set('search', trimmedSearch)
  }

  const response = await apiClient.get<PagedAvailableProjectUsersResponse>(
    `/projects/${projectId}/transfer-owner/candidates?${searchParams}`,
  )

  return toPageResult(response)
}
