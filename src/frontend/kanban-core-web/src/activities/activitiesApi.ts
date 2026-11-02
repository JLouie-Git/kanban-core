import { apiClient } from '../lib/api'

const ACTIVITY_PAGE_SIZE = 20

export type ActivityResource =
  | { type: 'project'; projectId: string }
  | { type: 'board'; projectId: string; boardId: string }
  | { type: 'task'; boardId: string; taskId: string }

export type ActivityUser = { userId: string | null; displayName: string; email: string | null }
export type ActivitySnapshot = { id: string; name: string | null; description: string | null }
export type ActivityFieldChange = {
  fieldName: string
  oldValue: string | null
  newValue: string | null
  oldValueLabel: string | null
  newValueLabel: string | null
}
export type Activity = {
  id: string
  eventType: string
  action: string
  isSignificantTaskActivity: boolean
  entityType: string
  entity: ActivitySnapshot
  occurredAt: string
  project: ActivitySnapshot | null
  board: ActivitySnapshot | null
  task: ActivitySnapshot | null
  parentCommentId: string | null
  fieldChanges: ActivityFieldChange[]
  actor: ActivityUser
  affectedMember: ActivityUser | null
  previousOwner: ActivityUser | null
  newOwner: ActivityUser | null
}
export type ActivityPage = { items: Activity[]; hasMore: boolean; nextCursor: string | null }

export function activityPath(resource: ActivityResource) {
  switch (resource.type) {
    case 'project': return `/projects/${resource.projectId}/activities`
    case 'board': return `/projects/${resource.projectId}/boards/${resource.boardId}/activities`
    case 'task': return `/boards/${resource.boardId}/tasks/${resource.taskId}/activities`
  }
}

export function getActivities(path: string, cursor: string | null) {
  const params = new URLSearchParams({ pageSize: String(ACTIVITY_PAGE_SIZE) })
  if (cursor) params.set('cursor', cursor)
  return apiClient.get<ActivityPage>(`${path}?${params}`)
}
