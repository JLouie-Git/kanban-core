import { apiClient } from '../lib/api'

const ACTIVITY_PAGE_SIZE = 20

export type ActivityResource =
  | { type: 'project'; projectId: string }
  | { type: 'board'; projectId: string; boardId: string }
  | { type: 'task'; boardId: string; taskId: string }
  | { type: 'account'; userId?: string }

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
export type AccountActivity = Pick<Activity, 'id' | 'action' | 'occurredAt' | 'fieldChanges' | 'actor'> & {
  eventType: typeof ACCOUNT_ACTIVITY_EVENT_TYPES[number]
  userId: string
}
export type ActivityPage = { items: (Activity | AccountActivity)[]; hasMore: boolean; nextCursor: string | null }
export type ActivityFilters = {
  actorUserId?: string
  systemOnly?: boolean
  eventType?: string
  startAt?: string
  endAt?: string
}

// Resource-history events from the backend ActivityEventType contract.
export const ACTIVITY_EVENT_TYPES = [
  'ProjectCreated', 'ProjectUpdated', 'ProjectDeleted', 'ProjectActivated', 'ProjectDeactivated', 'ProjectRestored', 'ProjectOwnershipTransferred',
  'BoardCreated', 'BoardUpdated', 'BoardDeleted', 'BoardActivated', 'BoardDeactivated', 'BoardRestored',
  'ColumnCreated', 'ColumnUpdated', 'ColumnDeleted', 'ColumnActivated', 'ColumnDeactivated', 'ColumnRestored', 'ColumnReordered',
  'StatusCreated', 'StatusUpdated', 'StatusDeleted', 'StatusActivated', 'StatusDeactivated', 'StatusRestored', 'StatusReordered',
  'TaskCreated', 'TaskUpdated', 'TaskDeleted', 'TaskActivated', 'TaskDeactivated', 'TaskRestored', 'TaskMoved', 'TaskReordered',
  'TaskStatusChanged', 'TaskAssigneeChanged', 'TaskDueDateChanged',
  'TaskCommentCreated', 'TaskCommentUpdated', 'TaskCommentDeleted',
  'TaskReplyCreated', 'TaskReplyUpdated', 'TaskReplyDeleted',
  'MembershipAdded', 'MembershipRoleChanged', 'MembershipRemoved', 'MembershipActivated', 'MembershipDeactivated',
] as const

export const ACCOUNT_PASSWORD_CHANGED = 'UserAccountPasswordChanged'
export const ACCOUNT_ACTIVITY_EVENT_TYPES = [
  'UserAccountCreated', 'UserAccountProfileUpdated', ACCOUNT_PASSWORD_CHANGED,
  'UserAccountEmailVerified', 'UserAccountActivated', 'UserAccountDeactivated',
  'UserAccountDeleted', 'UserAccountEmailChanged',
] as const

export function activityPath(resource: ActivityResource) {
  switch (resource.type) {
    case 'project': return `/projects/${resource.projectId}/activities`
    case 'board': return `/projects/${resource.projectId}/boards/${resource.boardId}/activities`
    case 'task': return `/boards/${resource.boardId}/tasks/${resource.taskId}/activities`
    case 'account': return resource.userId === undefined
      ? '/me/activities'
      : `/admin/users/${encodeURIComponent(resource.userId)}/activities`
  }
}

export function getActivities(path: string, cursor: string | null, filters: ActivityFilters = {}) {
  const params = new URLSearchParams({ pageSize: String(ACTIVITY_PAGE_SIZE) })
  if (cursor) params.set('cursor', cursor)
  for (const [key, value] of Object.entries(filters)) {
    if (value !== undefined && value !== '' && value !== false) params.set(key, String(value))
  }
  return apiClient.get<ActivityPage>(`${path}?${params}`)
}
