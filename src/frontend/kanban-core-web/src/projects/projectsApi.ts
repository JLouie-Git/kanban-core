import { apiClient } from '../lib/api'
import { toPageResult, type PageResult, type PagedApiResponse } from '../lib/pagination'

export type ProjectOverview = {
  id: string
  name: string
  description: string | null
  isActive: boolean
  updatedAt?: string
  boardCount?: number
  memberCount?: number
}

export type ProjectDetails = {
  name: string
  description: string | null
  isActive: boolean
  isOwner: boolean
  isActiveMember: boolean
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

export type ProjectPage = PageResult<ProjectOverview>

export type ProjectBoard = {
  id: string
  name: string
  startDate: string | null
  endDate: string | null
  status: string
  isActive: boolean
  taskCount?: number
}

export type ProjectBoardsPage = PageResult<ProjectBoard>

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

type PagedProjectResponse = PagedApiResponse<ProjectOverview>
type PagedProjectBoardsResponse = PagedApiResponse<ProjectBoard>

export async function getMyProjects(page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectResponse>(`/projects?${searchParams}`)

  return toPageResult(response)
}

export async function getProjectDetails(projectId: string) {
  return apiClient.get<ProjectDetails>(`/projects/${projectId}`)
}

export async function getProjectBoards(projectId: string, page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectBoardsResponse>(`/projects/${projectId}/boards?${searchParams}`)

  return toPageResult(response)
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

export async function transferProjectOwner(projectId: string, newOwnerId: string) {
  return apiClient.post<void>(`/projects/${projectId}/transfer-owner`, {
    newOwnerId,
  })
}
