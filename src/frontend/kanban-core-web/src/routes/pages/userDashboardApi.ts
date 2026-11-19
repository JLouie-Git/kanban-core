import type { TimelineData, TimelineRange } from '../../lib/timeline'
import { apiClient, ApiError } from '../../lib/api'
import type { ProjectDetails } from '../../projects/projectsApi'
import type { StatusOutcome } from '../../boards/statusOutcomes'
import { getMyProjects, getProjectDetails } from '../../projects/projectsApi'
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
  // The existing list sorts active projects by UpdatedAt; lookup only supports name order.
  for (let page = 1; ; page += 1) {
    const projects = await getMyProjects(page, PROJECT_PAGE_SIZE)
    for (const project of projects.items) {
      if (!project.isActive) return null
      try {
        const details = await getProjectDetails(project.id)
        if (details.isActive && details.isActiveMember) return { projectId: project.id, name: details.name }
      } catch (error) {
        if (!(error instanceof ApiError) || ![403, 404].includes(error.status)) throw error
      }
    }
    if (page >= projects.totalPages) return null
  }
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
