import { apiClient } from '../lib/api'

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

export type ProjectMembersPage = {
  items: ProjectMember[]
  pageNumber: number
  pageSize: number
  totalCount: number
  totalPages: number
}

type PagedProjectMembersResponse = {
  items?: ProjectMember[]
  page?: number
  pageNumber?: number
  pageSize?: number
  totalCount?: number
  totalPages?: number
}

function isPagedProjectMembersResponse(
  response: unknown,
): response is PagedProjectMembersResponse {
  return Boolean(
    response &&
    typeof response === 'object' &&
    'items' in response &&
    Array.isArray((response as PagedProjectMembersResponse).items),
  )
}

function toProjectMembersPage(
  response: PagedProjectMembersResponse | ProjectMember[] | undefined,
): ProjectMembersPage {
  if (isPagedProjectMembersResponse(response)) {
    const items = response.items ?? []

    return {
      items,
      pageNumber: response.page ?? response.pageNumber ?? 1,
      pageSize: response.pageSize ?? items.length,
      totalCount: response.totalCount ?? items.length,
      totalPages: response.totalPages ?? 1,
    }
  }

  const items = Array.isArray(response) ? response : []

  return {
    items,
    pageNumber: 1,
    pageSize: items.length,
    totalCount: items.length,
    totalPages: 1,
  }
}

export async function getProjectMembers(projectId: string, page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectMembersResponse>(
    `/projects/${projectId}/members?${searchParams}`,
  )

  return toProjectMembersPage(response)
}
