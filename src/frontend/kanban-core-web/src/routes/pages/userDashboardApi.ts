import type { TimelineData, TimelineRange } from '../../lib/timeline'
import { apiClient } from '../../lib/api'
import type { ProjectDetails } from '../../projects/projectsApi'
import type { StatusOutcome } from '../../boards/statusOutcomes'
import { toPageResult, type PagedApiResponse } from '../../lib/pagination'

const PROJECT_PAGE_SIZE = 20

export type ProgressProject = { projectId: string; name: string }
export type ProjectOutcomes = {
  unfinished: number
  completed: number
  cancelled: number
  rejected: number
  totalTasks: number
}

export async function getProgressProjects(search: string, page: number) {
  const query = new URLSearchParams({ page: String(page), pageSize: String(PROJECT_PAGE_SIZE) })
  if (search.trim()) query.set('search', search.trim())
  return toPageResult(await apiClient.get<PagedApiResponse<ProgressProject>>(`/me/dashboard/projects/lookup?${query}`))
}

export function getProjectOutcomes(projectId: string) {
  return apiClient.get<ProjectOutcomes>(`/me/dashboard/projects/${encodeURIComponent(projectId)}/outcomes`)
}

export async function getDefaultProgressProject(): Promise<ProgressProject | null> {
  const projects = await apiClient.get<PagedApiResponse<ProgressProject>>(
    '/me/dashboard/projects/lookup?page=1&pageSize=1&recentFirst=true',
  )
  return toPageResult(projects).items[0] ?? null
}

export type DashboardProject = {
  projectId: string
  name: string
  isActive: boolean
  owner: ProjectDetails['owner']
  activeBoardCount?: number | null
  activeMemberCount?: number | null
}

export function getDashboardProjects() {
  return apiClient.get<DashboardProject[]>('/me/dashboard/projects')
}

export type PersonalStatistics = {
  totalProjects: number
  ownedProjects: number
  assignedTasks: number
  completedTasks: number
}

export type AssignedTaskPreview = {
  taskId: string
  projectId: string
  boardId: string
  statusId: string
  title: string
  projectName: string
  boardName: string
  statusName: string
  outcome: StatusOutcome
  dueDate: string | null
  updatedAt: string
}

export type AssignedTaskFilter = 'unfinished' | 'completed' | 'cancelled' | 'rejected' | 'all'

export function getPersonalStatistics() {
  return apiClient.get<PersonalStatistics>('/me/dashboard/statistics')
}

export function getAssignedTaskPreview(outcome: AssignedTaskFilter) {
  const query = new URLSearchParams({ outcome })
  return apiClient.get<AssignedTaskPreview[]>(`/me/dashboard/tasks?${query}`)
}

export function getTaskCompletionTimeline(range: TimelineRange) {
  const query = new URLSearchParams({ range })
  return apiClient.get<TimelineData>(`/me/dashboard/tasks/completion-history?${query}`)
}
