import { apiClient } from '../../lib/api'
import type { ProjectDetails } from '../../projects/projectsApi'

export type DashboardProject = {
  projectId: string
  name: string
  description: string
  isActive: boolean
  owner: ProjectDetails['owner']
  createdAt: string
  updatedAt: string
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

type AssignedTaskPreview = {
  taskId: string
  title: string
  projectName: string
  boardName: string
  statusName: string
  dueDate: string
}

export type AssignedTaskFilter = 'unfinished' | 'completed' | 'cancelled' | 'rejected' | 'all'

export function getPersonalStatistics() {
  return apiClient.get<PersonalStatistics>('/me/dashboard/statistics')
}

export function getAssignedTaskPreview(outcome: AssignedTaskFilter) {
  const query = new URLSearchParams({ outcome })
  return apiClient.get<AssignedTaskPreview[]>(`/me/dashboard/tasks?${query}`)
}
