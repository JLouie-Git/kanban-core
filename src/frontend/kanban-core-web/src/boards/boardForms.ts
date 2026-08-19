import { ApiError } from '../lib/api'
import { getApiValidationMessages } from '../lib/requestState'

export const BOARD_NAME_MAX_LENGTH = 100
export const BOARD_DESCRIPTION_MAX_LENGTH = 2048
export const BOARD_COLUMN_NAME_MAX_LENGTH = 25
export const BOARD_STATUS_NAME_MAX_LENGTH = 25
export const BOARD_TASK_TITLE_MAX_LENGTH = 50
export const BOARD_TASK_DESCRIPTION_MAX_LENGTH = 5000

export type BoardFormErrors = {
  name?: string
  description?: string
  startDate?: string
  endDate?: string
  form?: string
}

export type BoardScheduleFormState = {
  name: string
  description: string
  startDate: string
  endDate: string
}

type BoardScheduleValidationOptions = {
  currentEndDate?: string
  currentStartDate?: string
  minEndDate?: string
  minStartDate?: string
}

type BoardManagementState = {
  isActive: boolean
  isActiveMember?: boolean
  isOwner: boolean
  isProjectActive: boolean
}

type NamedBoardResource = {
  id: string
  name: string
}

type BoardResourceNameValidationOptions = {
  editingId?: string | null
  existingItems?: NamedBoardResource[]
  maxLength: number
  name: string
  resourceLabel: string
}

export function canManageBoardResources(board: BoardManagementState | null | undefined) {
  return Boolean(board?.isOwner && board.isProjectActive && board.isActive)
}

export function canCreateBoardTasks(board: BoardManagementState | null | undefined) {
  return Boolean((board?.isOwner || board?.isActiveMember) && board?.isProjectActive && board?.isActive)
}

export function getTaskActionsUnavailableMessage(board: BoardManagementState | null | undefined) {
  if (!board) {
    return ''
  }

  if (!board.isProjectActive) {
    return 'Task actions are unavailable because this project is inactive.'
  }

  if (!board.isActive) {
    return 'Task actions are unavailable because this board is inactive.'
  }

  if (!board.isOwner && !board.isActiveMember) {
    return 'This board is read-only. You can view tasks, but you cannot create, edit, move, or delete them.'
  }

  return ''
}

export function formatDateInputValue(value: string | null | undefined) {
  return value ? value.slice(0, 10) : ''
}

export function isValidDateInputValue(value: string) {
  if (!value) {
    return true
  }

  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return false
  }

  const [year, month, day] = value.split('-').map(Number)
  const date = new Date(Date.UTC(year, month - 1, day))

  return date.getUTCFullYear() === year &&
    date.getUTCMonth() === month - 1 &&
    date.getUTCDate() === day
}

export function getDateInputFormatError(label: string, value: string) {
  return isValidDateInputValue(value) ? '' : `${label} must be a valid date.`
}

export function getTodayDateInputValue(date = new Date()) {
  return getUtcDateInputValue(date)
}

export function getBoardStartDateMinimumValue(date = new Date()) {
  const year = date.getUTCFullYear()
  const month = date.getUTCMonth()
  const day = date.getUTCDate()
  const targetMonthDate = new Date(Date.UTC(year, month - 1, 1))
  const daysInTargetMonth = new Date(Date.UTC(
    targetMonthDate.getUTCFullYear(),
    targetMonthDate.getUTCMonth() + 1,
    0,
  )).getUTCDate()

  targetMonthDate.setUTCDate(Math.min(day, daysInTargetMonth))

  return getUtcDateInputValue(targetMonthDate)
}

function getUtcDateInputValue(date: Date) {
  const year = date.getUTCFullYear()
  const month = String(date.getUTCMonth() + 1).padStart(2, '0')
  const day = String(date.getUTCDate()).padStart(2, '0')

  return `${year}-${month}-${day}`
}

export function getDateInputMinError(label: string, value: string, minValue: string, minLabel: string) {
  if (!value || !isValidDateInputValue(value) || !isValidDateInputValue(minValue)) {
    return ''
  }

  return value < minValue ? `${label} cannot be earlier than ${minLabel}.` : ''
}

export function toUtcIsoDate(value: string) {
  if (!value) {
    return null
  }

  const [year, month, day] = value.split('-').map(Number)

  return new Date(Date.UTC(year, month - 1, day)).toISOString()
}

export function getBoardFormValidationErrors(
  name: string,
  description: string,
  startDate: string,
  endDate: string,
  options: BoardScheduleValidationOptions = {},
): BoardFormErrors {
  const errors: BoardFormErrors = {}
  const trimmedName = name.trim()

  if (!trimmedName) {
    errors.name = 'Board name is required.'
  }

  if (trimmedName.length > BOARD_NAME_MAX_LENGTH) {
    errors.name = `Board name must be at most ${BOARD_NAME_MAX_LENGTH} characters.`
  }

  if (description.length > BOARD_DESCRIPTION_MAX_LENGTH) {
    errors.description = `Board description must be at most ${BOARD_DESCRIPTION_MAX_LENGTH} characters.`
  }

  const startDateFormatError = getDateInputFormatError('Start date', startDate)
  const endDateFormatError = getDateInputFormatError('End date', endDate)

  if (startDateFormatError) {
    errors.startDate = startDateFormatError
  }

  if (endDateFormatError) {
    errors.endDate = endDateFormatError
  }

  if (!errors.startDate && !errors.endDate && !startDate && endDate) {
    errors.startDate = 'Start date is required when an end date is set.'
  }

  if (
    options.minStartDate &&
    !errors.startDate &&
    startDate !== options.currentStartDate
  ) {
    const startDateMinError = getDateInputMinError('Start date', startDate, options.minStartDate, 'one month ago')
    if (startDateMinError) {
      errors.startDate = startDateMinError
    }
  }

  if (
    options.minEndDate &&
    !errors.endDate &&
    endDate !== options.currentEndDate
  ) {
    const endDateMinError = getDateInputMinError('End date', endDate, options.minEndDate, 'start date')
    if (endDateMinError) {
      errors.endDate = endDateMinError
    }
  }

  if (!errors.startDate && !errors.endDate && startDate && endDate && endDate < startDate) {
    errors.endDate = 'End date cannot be earlier than start date.'
  }

  return errors
}

export function getBoardScheduleFormPayload(form: BoardScheduleFormState) {
  const trimmedDescription = form.description.trim()

  return {
    name: form.name.trim(),
    description: trimmedDescription || null,
    startDate: toUtcIsoDate(form.startDate),
    endDate: toUtcIsoDate(form.endDate),
  }
}

export function getBoardResourceNameError({
  editingId = null,
  existingItems = [],
  maxLength,
  name,
  resourceLabel,
}: BoardResourceNameValidationOptions) {
  const trimmedName = name.trim()

  if (!trimmedName) {
    return `${resourceLabel} name is required.`
  }

  if (trimmedName.length > maxLength) {
    return `${resourceLabel} name must be at most ${maxLength} characters.`
  }

  const normalizedName = normalizeBoardResourceName(trimmedName)
  const nameExists = existingItems.some(item =>
    item.id !== editingId && normalizeBoardResourceName(item.name) === normalizedName,
  )

  if (nameExists) {
    return `${resourceLabel} name already exists for this board.`
  }

  return ''
}

export function toReadableBoardResourceMutationError(
  error: unknown,
  resourceLabel: 'board' | 'column' | 'status',
  fallback: string,
) {
  if (error instanceof ApiError) {
    const validationMessages = getApiValidationMessages(error.details)

    if (validationMessages.length > 0) {
      return validationMessages.join(' ')
    }

    if (error.status === 403) {
      return `You do not have permission to manage ${getResourcePlural(resourceLabel)} for this ${resourceLabel === 'board' ? 'project' : 'board'}.`
    }

    if (error.status === 404) {
      return resourceLabel === 'board'
        ? 'This board or project could not be found.'
        : `This board or ${resourceLabel} could not be found.`
    }

    if (error.status === 409) {
      return error.message || `This ${resourceLabel} change conflicts with the current ${resourceLabel === 'board' ? 'project' : 'board'} state.`
    }

    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function normalizeBoardResourceName(name: string) {
  return name.trim().toLocaleLowerCase()
}

function getResourcePlural(resourceLabel: 'board' | 'column' | 'status') {
  return resourceLabel === 'status' ? 'statuses' : `${resourceLabel}s`
}
