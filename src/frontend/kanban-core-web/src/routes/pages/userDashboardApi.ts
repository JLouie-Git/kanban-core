import { apiClient } from '../../lib/api'
import type { ProjectDetails } from '../../projects/projectsApi'
import type { StatusOutcome } from '../../boards/statusOutcomes'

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
