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

type PagedProjectMembersResponse = PagedApiResponse<ProjectMember>

export async function getProjectMembers(projectId: string, page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectMembersResponse>(
    `/projects/${projectId}/members?${searchParams}`,
  )

  return toPageResult(response)
}
