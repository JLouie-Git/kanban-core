import { apiClient } from '../lib/api'

export type ProjectOverview = {
  id: string
  name: string
  description: string | null
  isActive: boolean
}

export type ProjectDetails = {
  name: string
  description: string | null
  isActive: boolean
  isOwner: boolean
  startDate: string | null
  endDate: string | null
  createdAt: string
  updatedAt: string
  deactivatedAt: string | null
  owner: {
    userId: string
    displayName: string | null
    userName: string | null
    email: string | null
  }
  version: number
}

export type ProjectPage = {
  items: ProjectOverview[]
  pageNumber: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export type CreateProjectRequest = {
  name: string
  description: string
  startDate: string | null
  endDate: string | null
}

export type CreateProjectResponse = {
  id: string
  name: string
  description: string
}

export type UpdateProjectRequest = {
  name: string
  description: string
  startDate: string | null
  endDate: string | null
  version: number
}

type PagedProjectResponse = {
  items?: ProjectOverview[]
  page?: number
  pageNumber?: number
  pageSize?: number
  totalCount?: number
  totalPages?: number
}

function isPagedProjectResponse(response: unknown): response is PagedProjectResponse {
  return Boolean(
    response &&
    typeof response === 'object' &&
    'items' in response &&
    Array.isArray((response as PagedProjectResponse).items),
  )
}

function toProjectPage(response: ProjectOverview[] | PagedProjectResponse | undefined): ProjectPage {
  if (isPagedProjectResponse(response)) {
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

export async function getMyProjects(page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectResponse>(`/projects?${searchParams}`)

  return toProjectPage(response)
}

export async function getProjectDetails(projectId: string) {
  return apiClient.get<ProjectDetails>(`/projects/${projectId}`)
}

export async function createProject(request: CreateProjectRequest) {
  return apiClient.post<CreateProjectResponse>('/projects', request)
}

export async function updateProject(projectId: string, request: UpdateProjectRequest) {
  return apiClient.put<void>(`/projects/${projectId}`, request)
}

export async function deactivateProject(projectId: string, version: number) {
  return apiClient.delete<void>(`/projects/${projectId}?version=${version}`)
}

export async function reactivateProject(projectId: string, version: number) {
  return apiClient.post<void>(`/projects/${projectId}/reactivate?version=${version}`)
}
