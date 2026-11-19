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
export type ProjectStatusFilter = 'all' | 'active' | 'inactive'

export type ProjectBoard = {
  id: string
  name: string
  startDate: string | null
  endDate: string | null
  status: string
  finishedAt?: string | null
  isActive: boolean
  taskCount: number
}

export type ProjectBoardsPage = PageResult<ProjectBoard>

export type BoardDrawerDetails = {
  id: string
  name: string
  description: string | null
  startDate: string | null
  endDate: string | null
  isActive: boolean
  status: string
  finishedAt?: string | null
  createdAt: string
  updatedAt: string
  version: number
}

export type CreateBoardRequest = {
  name: string
  description: string | null
  startDate: string | null
  endDate: string | null
}

export type CreateBoardResponse = {
  id: string
  projectId: string
  name: string
  description: string | null
  startDate: string | null
  endDate: string | null
}

export type UpdateBoardRequest = {
  name: string
  description: string | null
  startDate: string | null
  endDate: string | null
  version: number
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

type PagedProjectResponse = PagedApiResponse<ProjectOverview>
type PagedProjectBoardsResponse = PagedApiResponse<ProjectBoard>

export async function getMyProjects(page = 1, pageSize = 20, ownedByMe = false, status: ProjectStatusFilter = 'all', search = '') {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  if (ownedByMe) {
    searchParams.set('ownedByMe', 'true')
  }
  if (status !== 'all') {
    searchParams.set('isActive', String(status === 'active'))
  }

  if (search.trim()) {
    searchParams.set('search', search.trim())
  }

  const response = await apiClient.get<PagedProjectResponse>(`/projects?${searchParams}`)

  return toPageResult(response)
}

export async function getProjectDetails(projectId: string) {
  return apiClient.get<ProjectDetails>(`/projects/${projectId}`)
}

export async function getProjectBoardList(projectId: string, page = 1, pageSize = 20) {
  const searchParams = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  })
  const response = await apiClient.get<PagedProjectBoardsResponse>(`/projects/${projectId}/boards/project-list?${searchParams}`)

  return toPageResult(response)
}

export async function getBoardDrawerDetails(projectId: string, boardId: string) {
  return apiClient.get<BoardDrawerDetails>(`/projects/${projectId}/boards/${boardId}/drawer`)
}

export async function createBoard(projectId: string, request: CreateBoardRequest) {
  return apiClient.post<CreateBoardResponse>(`/projects/${projectId}/boards`, request)
}

export async function updateBoard(projectId: string, boardId: string, request: UpdateBoardRequest) {
  return apiClient.patch<void>(`/projects/${projectId}/boards/${boardId}`, request)
}

export async function deactivateBoard(projectId: string, boardId: string, version: number) {
  return apiClient.delete<void>(`/projects/${projectId}/boards/${boardId}?version=${version}`)
}

export async function reactivateBoard(projectId: string, boardId: string, version: number) {
  return apiClient.patch<void>(`/projects/${projectId}/boards/${boardId}/reactivate?version=${version}`)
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
