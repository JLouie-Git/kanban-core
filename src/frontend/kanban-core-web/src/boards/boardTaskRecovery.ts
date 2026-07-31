import { ApiError } from '../lib/api'

export type TaskMutationRecovery = 'workspace' | 'columns' | 'statuses' | 'none'

export function getTaskMutationRecovery(error: unknown): TaskMutationRecovery {
  if (!(error instanceof ApiError)) {
    return 'none'
  }

  const message = error.message.trim().replace(/\.$/, '').toLowerCase()

  if (
    message === 'project is inactive'
    || message === 'board is inactive'
    || message === 'board not found'
  ) {
    return 'workspace'
  }

  if (
    message === 'column not found'
    || message === 'task is inactive'
    || message === 'column is inactive'
    || message === 'task cannot be reactivated while its column is inactive'
  ) {
    return 'columns'
  }

  if (
    message === 'status not found'
    || message === 'status is inactive'
    || message === 'task cannot be reactivated while its status is inactive'
  ) {
    return 'statuses'
  }

  return 'none'
}
