import { DrawerReturnAction } from '../../components/DrawerActions'
import { ActivityHistoryAction } from '../../activities/ActivityHistory'
import { MarkdownRenderer } from '../../components/MarkdownRenderer'
import { MarkdownEditor } from '../../components/MarkdownEditor'
import { isTerminalOutcome, getOutcomeLabel, type StatusOutcome } from '../../boards/statusOutcomes'
import { formatScheduleDate, getDueDateState } from '../../boards/taskDates'
import { type DragEvent, type FormEvent, type KeyboardEvent, type PointerEvent, type ReactNode, useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Link, useBlocker, useParams, useSearchParams } from 'react-router-dom'
import { subscribeToSignOutRequest } from '../../auth/authSessionEvents'
import { useBoardRealtime } from '../../realtime/useBoardRealtime'
import {
  createBoardColumn,
  createBoardStatus,
  createBoardTask,
  deleteBoardColumn,
  deleteBoardStatus,
  deleteBoardTask,
  getBoardColumnsWithTasks,
  getBoardTask,
  getBoardStatuses,
  getBoardWorkspace,
  getBoardWorkspaceSummary,
  getBoardTasks,
  moveBoardTask,
  reorderBoardColumn,
  reorderBoardStatus,
  updateBoardTask,
  updateBoardTaskActiveState,
  updateBoardColumn,
  updateBoardColumnActiveState,
  updateBoardStatus,
  updateBoardStatusActiveState,
  type BoardColumnWithTasks,
  type BoardStatus,
  type BoardTask,
  type BoardTaskDetails,
  type BoardWorkspace,
} from '../../boards/boardApi'
import {
  BOARD_COLUMN_NAME_MAX_LENGTH,
  BOARD_STATUS_NAME_MAX_LENGTH,
  BOARD_TASK_DESCRIPTION_MAX_LENGTH,
  BOARD_TASK_TITLE_MAX_LENGTH,
  canCreateBoardTasks,
  canManageBoardResources,
  getTaskActionsUnavailableMessage,
  getDateInputFormatError,
  getDateInputMinError,
  getTodayDateInputValue,
  getBoardResourceNameError,
  toUtcIsoDate,
  toReadableBoardResourceMutationError,
} from '../../boards/boardForms'
import { compareTaskDraft, mergeTaskDraft, taskServerFields, toTaskDraft, type TaskDraft } from '../../boards/taskDraft'
import { getTaskMutationRecovery } from '../../boards/boardTaskRecovery'
import { TaskComments } from '../../boards/TaskComments'
import { EmptyState, ErrorState, LoadingIndicator, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { getApiValidationMessages, useRequestQuery } from '../../lib/requestState'
import { useDebouncedValue } from '../../lib/useDebouncedValue'
import { getProjectMembers, type ProjectMember } from '../../projects/projectMembersApi'

const STATUS_ROW_ANIMATION_MS = 420
const COLUMN_LANE_ANIMATION_MS = 280
const TASK_REALTIME_REFRESH_WINDOW_MS = 50
const COLUMN_EDGE_SCROLL_ZONE_PX = 80
const COLUMN_EDGE_SCROLL_MAX_SPEED = 4
const COLUMN_EDGE_SCROLL_DELAY_MS = 280

function toReadableBoardWorkspaceError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view this board.'
    }

    if (error.status === 404) {
      return 'This board could not be loaded.'
    }

    if (error.status === 409) {
      return error.message || 'This board is unavailable in the current project state.'
    }

    return error.message || 'Unable to load this board. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function toReadableColumnMutationError(error: unknown, fallback: string) {
  return toReadableBoardResourceMutationError(error, 'column', fallback)
}

function toReadableStatusMutationError(error: unknown, fallback: string) {
  return toReadableBoardResourceMutationError(error, 'status', fallback)
}

type ColumnMutationRecovery = 'workspace' | 'columns' | 'none'
type StatusMutationRecovery = 'workspace' | 'statuses' | 'none'

class PartialTaskUpdateError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'PartialTaskUpdateError'
  }
}

class StaleTaskUpdateError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'StaleTaskUpdateError'
  }
}

class MissingTaskUpdateError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'MissingTaskUpdateError'
  }
}

class TaskWorkspaceRecoveryError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'TaskWorkspaceRecoveryError'
  }
}

class InactiveTaskFormStateError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'InactiveTaskFormStateError'
  }
}

function isTaskConcurrencyError(error: unknown) {
  if (!(error instanceof ApiError) || error.status !== 409) {
    return false
  }

  const message = error.message.trim().replace(/\.$/, '').toLowerCase()
  return message === 'task was modified by another user'
    || isTaskOrderConcurrencyError(error)
}

function isTaskOrderConcurrencyError(error: unknown) {
  return error instanceof ApiError
    && error.status === 409
    && error.message.trim().replace(/\.$/, '').toLowerCase() === 'task order was modified by another user'
}

function isMissingTaskError(error: unknown) {
  return error instanceof ApiError
    && error.status === 404
    && error.message.trim().replace(/\.$/, '').toLowerCase() === 'task not found'
}

function getColumnMutationRecovery(error: unknown): ColumnMutationRecovery {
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
    || message === 'column contains tasks'
    || message === 'column was modified by another user'
    || message === 'column order was modified by another user'
    || message === 'column is already active'
    || message === 'column is already inactive'
    || message === 'column must be inactive before it can be permanently deleted'
  ) {
    return 'columns'
  }

  return 'none'
}

function getStatusMutationRecovery(error: unknown): StatusMutationRecovery {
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
    message === 'status not found'
    || message === 'status contains tasks'
    || message === 'status was modified by another user'
    || message === 'status order was modified by another user'
    || message === 'status is already active'
    || message === 'status is already inactive'
    || message === 'status must be inactive before it can be permanently deleted'
  ) {
    return 'statuses'
  }

  return 'none'
}

function toReadableTaskMutationError(error: unknown, fallback: string) {
  if (error instanceof ApiError) {
    const validationMessages = getApiValidationMessages(error.details)

    if (validationMessages.length > 0) {
      return validationMessages.join(' ')
    }

    if (error.status === 403) {
      return 'You do not have permission to manage tasks for this board.'
    }

    if (error.status === 404) {
      return error.message || 'This board, column, status, or assignee could not be found.'
    }

    if (error.status === 409) {
      return error.message || 'This task change conflicts with the current board state.'
    }

    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function toReadableTaskDetailsError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 400) {
      return 'This task link is invalid.'
    }

    if (error.status === 403) {
      return 'You do not have permission to view this task.'
    }

    if (error.status === 404) {
      return 'This task could not be found.'
    }

    if (error.status === 409) {
      return error.message || 'This task is unavailable in the current board state.'
    }

    return error.message || 'Unable to load task details. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function getColumnNameError(name: string) {
  return getBoardResourceNameError({
    maxLength: BOARD_COLUMN_NAME_MAX_LENGTH,
    name,
    resourceLabel: 'Column',
  })
}

function waitForStatusDeleteAnimation() {
  return new Promise(resolve => {
    window.setTimeout(resolve, STATUS_ROW_ANIMATION_MS)
  })
}

function waitForColumnLaneAnimation() {
  return new Promise(resolve => {
    window.setTimeout(resolve, COLUMN_LANE_ANIMATION_MS)
  })
}

function getStatusNameError(name: string, statuses: BoardStatus[], editingStatusId?: string | null) {
  return getBoardResourceNameError({
    editingId: editingStatusId,
    existingItems: statuses,
    maxLength: BOARD_STATUS_NAME_MAX_LENGTH,
    name,
    resourceLabel: 'Status',
  })
}

function getTaskTitleError(title: string) {
  const trimmedTitle = title.trim()

  if (!trimmedTitle) {
    return 'Task title is required.'
  }

  if (trimmedTitle.length > BOARD_TASK_TITLE_MAX_LENGTH) {
    return `Task title must be at most ${BOARD_TASK_TITLE_MAX_LENGTH} characters.`
  }

  return ''
}

function getTaskDescriptionError(description: string) {
  if (description.length > BOARD_TASK_DESCRIPTION_MAX_LENGTH) {
    return `Task description must be at most ${BOARD_TASK_DESCRIPTION_MAX_LENGTH} characters.`
  }

  return ''
}

function formatBoardStatus(value: string | null | undefined) {
  if (!value) {
    return 'Unknown'
  }

  return value
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
}

function getTaskStatusName(task: BoardTask, statuses: BoardStatus[]) {
  return statuses.find(status => status.id === task.statusId)?.name ?? 'Status not set'
}

function getTaskAssigneeLabel(task: BoardTask) {
  if (!task.assigneeUserId) {
    return 'Unassigned'
  }

  return (
    task.assigneeDisplayName?.trim() ||
    task.assigneeUserName?.trim() ||
    'Assigned user'
  )
}

function getProjectMemberLabel(member: ProjectMember) {
  return (
    member.displayName?.trim() ||
    member.userName.trim() ||
    member.email.trim() ||
    member.userId
  )
}

function getProjectMemberOptionTitle(member: ProjectMember) {
  const displayName = member.displayName?.trim()
  const userName = member.userName.trim()

  if (displayName && displayName !== userName) {
    return `${displayName} / ${userName}`
  }

  return displayName || userName || member.email.trim() || member.userId
}

function toReadableTaskAssigneeLoadError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view project members.'
    }

    return error.message || 'Unable to load active members.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function sortByOrder<T extends { order: number }>(items: T[]) {
  return [...items].sort((first, second) => first.order - second.order)
}

function canConsumeVerticalWheel(element: HTMLElement, deltaY: number) {
  if (element.scrollHeight <= element.clientHeight) {
    return false
  }

  if (deltaY < 0) {
    return element.scrollTop > 0
  }

  return element.scrollTop + element.clientHeight < element.scrollHeight
}

function CreateColumnIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <rect x="4" y="5" width="5" height="14" rx="1.5" />
      <rect x="15" y="5" width="5" height="14" rx="1.5" />
      <path d="M12 9v6" />
      <path d="M9 12h6" />
    </svg>
  )
}

function CreateStatusIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M7 7h10" />
      <path d="M7 17h10" />
      <circle cx="12" cy="12" r="3" />
      <path d="M17 12h3" />
    </svg>
  )
}

function CreateTaskIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <rect x="4" y="4" width="16" height="16" rx="2" />
      <path d="m8 12 2 2 4-5" />
      <path d="M15 15h2" />
    </svg>
  )
}

function AddTaskIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M12 5v14" />
      <path d="M5 12h14" />
    </svg>
  )
}

function DueDateIcon() {
  return (
    <svg className="board-task-card-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <rect x="4" y="5" width="16" height="15" rx="2" />
      <path d="M8 3v4" />
      <path d="M16 3v4" />
      <path d="M4 10h16" />
    </svg>
  )
}

function AssigneeIcon() {
  return (
    <svg className="board-task-card-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="12" cy="8" r="4" />
      <path d="M5 21a7 7 0 0 1 14 0" />
    </svg>
  )
}

function BackToProjectIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="m12 19-7-7 7-7" />
      <path d="M19 12H5" />
    </svg>
  )
}

function EditColumnIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M12 20h9" />
      <path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z" />
    </svg>
  )
}

function DeleteColumnIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M3 6h18" />
      <path d="M8 6V4h8v2" />
      <path d="M6 6l1 15h10l1-15" />
      <path d="M10 11v5" />
      <path d="M14 11v5" />
    </svg>
  )
}

function isTaskDeleteConflict(error: unknown) {
  if (!(error instanceof ApiError) || error.status !== 409) {
    return false
  }

  const message = error.message.trim().replace(/\.$/, '').toLowerCase()
  return message === 'task must be inactive before it can be permanently deleted'
    || message === 'tasks with comments or replies cannot be permanently deleted'
    || message === 'tasks with significant activity history cannot be permanently deleted'
    || message === 'task was modified by another user'
}

function LifecycleIcon({ action }: { action: 'deactivate' | 'reactivate' }) {
  if (action === 'deactivate') {
    return (
      <svg className="board-action-icon lifecycle-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
        <circle cx="12" cy="12" r="8" />
        <path d="M8.5 12h7" />
      </svg>
    )
  }

  return (
    <svg className="board-action-icon lifecycle-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M19 8a7.5 7.5 0 0 0-12.8-1.6L4 9" />
      <path d="M4 4v5h5" />
      <path d="M5 16a7.5 7.5 0 0 0 12.8 1.6L20 15" />
      <path d="M20 20v-5h-5" />
    </svg>
  )
}

function MoreActionsIcon() {
  return (
    <svg className="board-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="5" cy="12" r="1" />
      <circle cx="12" cy="12" r="1" />
      <circle cx="19" cy="12" r="1" />
    </svg>
  )
}

function CloseModalIcon() {
  return (
    <svg className="project-drawer-close-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M18 6 6 18" />
      <path d="m6 6 12 12" />
    </svg>
  )
}

function ConfirmActionIcon() {
  return (
    <svg className="project-side-action-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d="m20 6-11 11-5-5" />
    </svg>
  )
}

function CancelActionIcon() {
  return (
    <svg className="project-side-action-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d="M18 6 6 18" />
      <path d="m6 6 12 12" />
    </svg>
  )
}

function ExpandingActionButton({
  children,
  className = '',
  disabled = false,
  displayLabel,
  label,
  onClick,
}: {
  children: ReactNode
  className?: string
  disabled?: boolean
  displayLabel?: string
  label: string
  onClick: () => void
}) {
  return (
    <button
      type="button"
      className={['board-expanding-action', className].filter(Boolean).join(' ')}
      aria-label={label}
      title={label}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
      <span className="board-action-label">{displayLabel ?? label}</span>
    </button>
  )
}

function ColumnIconButton({
  children,
  className = '',
  disabled = false,
  label,
  onClick,
}: {
  children: ReactNode
  className?: string
  disabled?: boolean
  label: string
  onClick: () => void
}) {
  return (
    <button
      type="button"
      className={['board-column-icon-action', className].filter(Boolean).join(' ')}
      aria-label={label}
      title={label}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </button>
  )
}

function ColumnActionsMenu({
  column,
  disabled,
  onActiveState,
  onDelete,
  onEdit,
}: {
  column: BoardColumnWithTasks
  disabled: boolean
  onActiveState: () => void
  onDelete: () => void
  onEdit: () => void
}) {
  const [isOpen, setIsOpen] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)
  const lifecycleLabel = column.isActive === false ? 'Reactivate' : 'Deactivate'

  useEffect(() => {
    if (!isOpen) return

    function closeOnOutsideClick(event: globalThis.PointerEvent) {
      if (!menuRef.current?.contains(event.target as Node)) {
        setIsOpen(false)
      }
    }

    function closeOnEscape(event: globalThis.KeyboardEvent) {
      if (event.key === 'Escape') {
        setIsOpen(false)
      }
    }

    document.addEventListener('pointerdown', closeOnOutsideClick)
    document.addEventListener('keydown', closeOnEscape)
    return () => {
      document.removeEventListener('pointerdown', closeOnOutsideClick)
      document.removeEventListener('keydown', closeOnEscape)
    }
  }, [isOpen])

  function runAction(action: () => void) {
    setIsOpen(false)
    action()
  }

  return (
    <div className="board-column-actions" ref={menuRef}>
      <ColumnIconButton
        disabled={disabled}
        label={`More actions for ${column.name}`}
        onClick={() => setIsOpen(current => !current)}
      >
        <MoreActionsIcon />
      </ColumnIconButton>
      {isOpen ? (
        <div className="board-column-action-menu" role="menu" aria-label={`${column.name} column actions`}>
          <button type="button" role="menuitem" disabled={disabled} onClick={() => runAction(onEdit)}>
            <EditColumnIcon />
            <span>Edit</span>
          </button>
          <button
            type="button"
            className={`lifecycle-action-${column.isActive === false ? 'reactivate' : 'deactivate'}`}
            role="menuitem"
            disabled={disabled}
            onClick={() => runAction(onActiveState)}
          >
            <LifecycleIcon action={column.isActive === false ? 'reactivate' : 'deactivate'} />
            <span>{lifecycleLabel}</span>
          </button>
          {column.isActive === false ? (
            <button
              type="button"
              className="board-column-action-menu-danger"
              role="menuitem"
              disabled={disabled}
              onClick={() => runAction(onDelete)}
            >
              <DeleteColumnIcon />
              <span>Delete</span>
            </button>
          ) : null}
        </div>
      ) : null}
    </div>
  )
}

function ColumnFormModal({
  column,
  isSaving,
  onClose,
  onSubmit,
}: {
  column?: BoardColumnWithTasks | null
  isSaving: boolean
  onClose: () => void
  onSubmit: (name: string) => Promise<void>
}) {
  const [name, setName] = useState(column?.name ?? '')
  const [nameError, setNameError] = useState('')
  const [formError, setFormError] = useState('')
  const title = column ? 'Edit column' : 'Create column'
  const submitLabel = column ? 'Update' : 'Create'

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    const nextNameError = getColumnNameError(name)
    if (nextNameError) {
      setNameError(nextNameError)
      return
    }

    setNameError('')
    setFormError('')

    try {
      await onSubmit(name.trim())
    } catch (error) {
      setFormError(toReadableColumnMutationError(error, `Unable to ${column ? 'update' : 'create'} column. Please try again.`))
    }
  }

  return (
    <div className="modal-backdrop" role="presentation">
      <section
        className="create-project-modal column-form-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="column-form-title"
      >
        <div className="modal-header">
          <div>
            <p className="eyebrow">Board columns</p>
            <h2 id="column-form-title">{title}</h2>
          </div>
        </div>

        <form className="login-form project-form" noValidate onSubmit={handleSubmit}>
          {formError ? (
            <p className="form-error" role="alert">
              {formError}
            </p>
          ) : null}

          <div className="form-field">
            <label htmlFor="column-name">Column name</label>
            <input
              id="column-name"
              type="text"
              name="name"
              value={name}
              maxLength={BOARD_COLUMN_NAME_MAX_LENGTH}
              disabled={isSaving}
              aria-invalid={Boolean(nameError)}
              aria-describedby={nameError ? 'column-name-error' : undefined}
              onChange={(event) => {
                setName(event.target.value)
                setNameError('')
                setFormError('')
              }}
            />
            {nameError ? (
              <p id="column-name-error" className="field-error">
                {nameError}
              </p>
            ) : null}
          </div>

          <div className="form-actions">
            <button type="submit" disabled={isSaving}>
              {isSaving ? 'Saving...' : submitLabel}
            </button>
            <button type="button" className="cancel-button" disabled={isSaving} onClick={onClose}>
              Cancel
            </button>
          </div>
        </form>
      </section>
    </div>
  )
}

type TaskFormValues = TaskDraft

type TaskFormErrors = Partial<Record<keyof TaskFormValues | 'form', string>>

type TaskSelectOption = {
  id: string
  name: string
}

function getNextTaskSelectIndex(index: number, optionCount: number, direction: 1 | -1) {
  if (optionCount === 0) {
    return -1
  }

  if (index < 0) {
    return direction === 1 ? 0 : optionCount - 1
  }

  return (index + direction + optionCount) % optionCount
}

function TaskSelectDropdown({
  describedBy,
  disabled,
  emptyLabel,
  hasError,
  id,
  listLabel,
  onChange,
  options,
  value,
}: {
  describedBy?: string
  disabled?: boolean
  emptyLabel: string
  hasError?: boolean
  id: string
  listLabel: string
  onChange: (value: string) => void
  options: TaskSelectOption[]
  value: string
}) {
  const [isOpen, setIsOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(-1)
  const triggerRef = useRef<HTMLButtonElement | null>(null)
  const wrapperRef = useRef<HTMLDivElement | null>(null)
  const optionRefs = useRef<Array<HTMLButtonElement | null>>([])
  const selectedIndex = options.findIndex(option => option.id === value)
  const selectedOption = selectedIndex >= 0 ? options[selectedIndex] : null
  const isDisabled = disabled || options.length === 0

  function focusOption(index: number) {
    window.requestAnimationFrame(() => {
      optionRefs.current[index]?.focus()
    })
  }

  function openList(index = selectedIndex >= 0 ? selectedIndex : 0) {
    if (isDisabled) {
      return
    }

    const nextIndex = Math.min(Math.max(index, 0), options.length - 1)
    setIsOpen(true)
    setActiveIndex(nextIndex)
    focusOption(nextIndex)
  }

  function closeList({ restoreFocus = false } = {}) {
    setIsOpen(false)
    setActiveIndex(-1)

    if (restoreFocus) {
      window.requestAnimationFrame(() => {
        triggerRef.current?.focus()
      })
    }
  }

  function selectOption(option: TaskSelectOption) {
    onChange(option.id)
    closeList({ restoreFocus: true })
  }

  function handleTriggerKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      openList(selectedIndex >= 0 ? selectedIndex : 0)
      return
    }

    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault()
      if (isOpen) {
        closeList()
      } else {
        openList()
      }
      return
    }

    if (event.key === 'Escape' && isOpen) {
      event.stopPropagation()
      closeList()
    }
  }

  function handleOptionKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      const nextIndex = getNextTaskSelectIndex(index, options.length, event.key === 'ArrowDown' ? 1 : -1)
      setActiveIndex(nextIndex)
      focusOption(nextIndex)
      return
    }

    if (event.key === 'Home') {
      event.preventDefault()
      setActiveIndex(0)
      focusOption(0)
      return
    }

    if (event.key === 'End') {
      event.preventDefault()
      const lastIndex = options.length - 1
      setActiveIndex(lastIndex)
      focusOption(lastIndex)
      return
    }

    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault()
      selectOption(options[index])
      return
    }

    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      closeList({ restoreFocus: true })
    }
  }

  return (
    <div
      className="task-select-picker"
      ref={wrapperRef}
      onBlur={(event) => {
        const nextFocusedElement = event.relatedTarget
        if (nextFocusedElement instanceof Node && wrapperRef.current?.contains(nextFocusedElement)) {
          return
        }

        closeList()
      }}
    >
      <button
        id={id}
        type="button"
        ref={triggerRef}
        className="task-select-trigger"
        disabled={isDisabled}
        aria-haspopup="listbox"
        aria-expanded={isOpen}
        aria-controls={`${id}-options`}
        aria-invalid={hasError}
        aria-describedby={describedBy}
        onClick={() => {
          if (isOpen) {
            closeList()
          } else {
            openList()
          }
        }}
        onKeyDown={handleTriggerKeyDown}
      >
        <span>{selectedOption?.name ?? emptyLabel}</span>
        <span className="task-select-chevron" aria-hidden="true" />
      </button>
      {isOpen ? (
        <div id={`${id}-options`} className="task-select-options" role="listbox" aria-label={listLabel}>
          {options.map((option, index) => (
            <button
              key={option.id}
              type="button"
              ref={(element) => {
                optionRefs.current[index] = element
              }}
              className="task-select-option"
              role="option"
              aria-selected={option.id === value}
              onClick={() => selectOption(option)}
              onKeyDown={(event) => handleOptionKeyDown(event, index)}
              onMouseEnter={() => setActiveIndex(index)}
              tabIndex={activeIndex === index ? 0 : -1}
            >
              {option.name}
            </button>
          ))}
        </div>
      ) : null}
    </div>
  )
}

const taskDescriptionPreviewLength = 240
const taskDescriptionPreviewLines = 3

function ExpandableTaskDescription({ value, renderMarkdown = true }: { value: string; renderMarkdown?: boolean }) {
  const [isExpanded, setIsExpanded] = useState(false)
  const preview = value.split('\n').slice(0, taskDescriptionPreviewLines).join('\n')
    .slice(0, taskDescriptionPreviewLength)
  const isLongDescription = preview.length < value.length

  return <>
    {renderMarkdown ? <div className={isLongDescription && !isExpanded ? 'task-description-collapsed' : undefined}>
      <MarkdownRenderer value={value} />
    </div> : <span>{isLongDescription && !isExpanded ? `${preview.trimEnd()}…` : value}</span>}
    {isLongDescription ? (
      <button
        type="button"
        className="task-description-toggle"
        aria-expanded={isExpanded}
        onClick={() => setIsExpanded(current => !current)}
      >
        {isExpanded ? 'See less' : 'See more'}
      </button>
    ) : null}
  </>
}

function TaskFormModal({
  columns,
  initialColumnId,
  initialTask,
  isSaving,
  onClose,
  onSubmit,
  projectId,
  statuses,
  variant = 'modal',
  latestTask,
  refreshRevision = 0,
  saveBlocked = false,
  onDirtyChange,
  onSaveBlockedChange,
  onReviewLoaded,
}: {
  columns: BoardColumnWithTasks[]
  initialColumnId: string
  initialTask?: BoardTaskDetails | null
  isSaving: boolean
  onClose: () => void
  onSubmit: (values: TaskFormValues, baseline?: BoardTaskDetails) => Promise<void>
  projectId: string
  statuses: BoardStatus[]
  variant?: 'modal' | 'drawer'
  latestTask?: BoardTask
  refreshRevision?: number
  saveBlocked?: boolean
  onDirtyChange?: (dirty: boolean) => void
  onSaveBlockedChange?: (blocked: boolean) => void
  onReviewLoaded?: (task: BoardTaskDetails) => void
}) {
  const [values, setValues] = useState<TaskFormValues>({
    assigneeUserId: initialTask?.assigneeUserId ?? '',
    columnId: initialTask?.columnId ?? (initialColumnId || columns[0]?.id || ''),
    description: initialTask?.description ?? '',
    dueDate: initialTask?.dueDate.slice(0, 10) ?? '',
    statusId: initialTask && statuses.find(status => status.id === initialTask.statusId)?.isActive === false
      ? statuses.find(status => status.isActive !== false)?.id ?? initialTask.statusId
      : initialTask?.statusId ?? (statuses[0]?.id || ''),
    title: initialTask?.title ?? '',
  })
  const [baseline, setBaseline] = useState(initialTask)
  const [needsReview, setNeedsReview] = useState(false)
  const [review, setReview] = useState<{ task: BoardTaskDetails; revision: number } | null>(null)
  const [choices, setChoices] = useState<Partial<Record<keyof TaskDraft, 'draft' | 'server'>>>({})
  const [reviewError, setReviewError] = useState('')
  const [unavailable, setUnavailable] = useState(false)
  const [isReviewLoading, setIsReviewLoading] = useState(false)
  const reviewDialog = useRef<HTMLElement>(null)
  useEffect(() => {
    if (!review) return
    const previousFocus = document.activeElement
    reviewDialog.current?.focus()
    return () => { if (previousFocus instanceof HTMLElement) previousFocus.focus() }
  }, [review])
  const reviewRequest = useRef(0)
  const currentRevision = useRef(refreshRevision)
  useEffect(() => {
    currentRevision.current = refreshRevision
    return () => { reviewRequest.current += 1 }
  }, [refreshRevision])
  const hasNewVersion = Boolean(baseline && latestTask && latestTask.version > baseline.version)
  const reviewRequired = needsReview || hasNewVersion
  const detectionRevision = useRef(refreshRevision)
  const [isCheckingUpdate, setIsCheckingUpdate] = useState(false)
  useEffect(() => {
    if (!baseline || isSaving || detectionRevision.current === refreshRevision) {
      setIsCheckingUpdate(false)
      return
    }
    detectionRevision.current = refreshRevision
    let cancelled = false
    setIsCheckingUpdate(true)
    void getBoardTask(baseline.boardId, baseline.id).then(server => {
      if (!cancelled && server.version > baseline.version) setNeedsReview(true)
      if (!cancelled && !server.isActive) setUnavailable(true)
    }).catch(error => {
      if (!cancelled) {
        setNeedsReview(true)
        setReviewError(toReadableTaskDetailsError(error))
        if (error instanceof ApiError && [403, 404].includes(error.status)) setUnavailable(true)
      }
    }).finally(() => { if (!cancelled) setIsCheckingUpdate(false) })
    return () => { cancelled = true }
  }, [baseline, isSaving, refreshRevision])
  const savingBlocked = saveBlocked || unavailable || baseline?.isActive === false || isReviewLoading || isCheckingUpdate
  useEffect(() => { onSaveBlockedChange?.(Boolean(savingBlocked)) }, [onSaveBlockedChange, savingBlocked])
  const dirty = Boolean(baseline && compareTaskDraft(toTaskDraft(baseline), values, toTaskDraft(baseline)).length)
  useEffect(() => { onDirtyChange?.(dirty) }, [dirty, onDirtyChange])
  useEffect(() => {
    function warnBeforeLeaving(event: BeforeUnloadEvent) {
      if (dirty) { event.preventDefault(); event.returnValue = '' }
    }
    window.addEventListener('beforeunload', warnBeforeLeaving)
    return () => window.removeEventListener('beforeunload', warnBeforeLeaving)
  }, [dirty])

  async function reviewUpdates() {
    if (!baseline || isReviewLoading) return
    const request = ++reviewRequest.current
    const revision = currentRevision.current
    setIsReviewLoading(true)
    setReviewError('')
    setReview(null)
    try {
      const server = await getBoardTask(baseline.boardId, baseline.id)
      if (request !== reviewRequest.current || revision !== currentRevision.current) return
      onReviewLoaded?.(server)
      setReview({ task: server, revision })
      setChoices({})
    } catch (error) {
      if (request === reviewRequest.current) {
        setReviewError(toReadableTaskDetailsError(error))
        if (error instanceof ApiError && [403, 404].includes(error.status)) setUnavailable(true)
      }
    } finally {
      setIsReviewLoading(false)
    }
  }

  function confirmReview() {
    if (!review || !baseline || review.revision !== currentRevision.current
      || (latestTask && latestTask.version > review.task.version)) return
    const merged = mergeTaskDraft(toTaskDraft(baseline), values, toTaskDraft(review.task), choices)
    setValues(merged)
    setBaseline(review.task)
    setUnavailable(!review.task.isActive)
    if (merged.assigneeUserId === (review.task.assigneeUserId ?? '')) setSelectedAssigneeLabel(getTaskAssigneeLabel(review.task))
    setNeedsReview(false)
    setReview(null)
    setErrors({})
  }

  function handleReviewKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (event.key === 'Escape') {
      event.stopPropagation()
      setReview(null)
      return
    }
    if (event.key !== 'Tab') return
    const controls = event.currentTarget.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled)')
    const first = controls[0]
    const last = controls[controls.length - 1]
    if (event.shiftKey && (document.activeElement === first || document.activeElement === event.currentTarget)) {
      event.preventDefault()
      last?.focus()
    } else if (!event.shiftKey && (document.activeElement === last || document.activeElement === event.currentTarget)) {
      event.preventDefault()
      first?.focus()
    }
  }

  const [errors, setErrors] = useState<TaskFormErrors>({})
  const [hasSubmitted, setHasSubmitted] = useState(false)
  const [assigneeSearch, setAssigneeSearch] = useState('')
  const [isAssigneeListOpen, setIsAssigneeListOpen] = useState(false)
  const [selectedAssigneeLabel, setSelectedAssigneeLabel] = useState(
    initialTask?.assigneeUserId ? getTaskAssigneeLabel(initialTask) : '',
  )
  const debouncedAssigneeSearch = useDebouncedValue(assigneeSearch, 250)
  const columnOptions = columns.filter(column => column.isActive !== false).map(column => ({
    id: column.id,
    name: column.name,
  }))
  if (baseline && !columnOptions.some(column => column.id === baseline.columnId)) {
    columnOptions.unshift({
      id: baseline.columnId,
      name: 'Current column',
    })
  }
  const selectedColumnId = columnOptions.some(column => column.id === values.columnId)
    ? values.columnId
    : baseline ? values.columnId : columnOptions[0]?.id || ''
  const statusOptions = statuses.filter(status => status.isActive !== false).map(status => ({
    id: status.id,
    name: status.name,
  }))
  const currentStatus = baseline
    ? statuses.find(status => status.id === baseline.statusId)
    : undefined
  if (baseline && !currentStatus) {
    statusOptions.unshift({
      id: baseline.statusId,
      name: 'Current status',
    })
  }
  const selectedStatusId = statusOptions.some(status => status.id === values.statusId)
    ? values.statusId
    : baseline ? values.statusId : statusOptions[0]?.id || ''
  const resolvedValues = {
    ...values,
    columnId: selectedColumnId,
    statusId: selectedStatusId,
  }
  const loadAssigneeOptions = useCallback(
    () => getProjectMembers(projectId, 1, 8, debouncedAssigneeSearch, 'active'),
    [debouncedAssigneeSearch, projectId],
  )
  const {
    data: assigneesPage,
    error: assigneeLoadError,
    isLoading: isLoadingAssignees,
  } = useRequestQuery({
    enabled: Boolean(projectId),
    getErrorMessage: toReadableTaskAssigneeLoadError,
    load: loadAssigneeOptions,
  })
  const assigneeOptions = assigneesPage?.items ?? []
  const todayDateInputValue = getTodayDateInputValue()
  const initialDueDateValue = baseline?.dueDate.slice(0, 10) ?? ''
  const minimumDueDate = initialDueDateValue && initialDueDateValue < todayDateInputValue
    ? initialDueDateValue
    : todayDateInputValue

  function validateForm() {
    const nextErrors: TaskFormErrors = {}
    const titleError = getTaskTitleError(resolvedValues.title)
    const descriptionError = getTaskDescriptionError(resolvedValues.description)

    if (titleError) {
      nextErrors.title = titleError
    }

    if (descriptionError) {
      nextErrors.description = descriptionError
    }

    if (!resolvedValues.columnId || columns.find(column => column.id === resolvedValues.columnId)?.isActive === false) {
      nextErrors.columnId = 'Column is required.'
    }

    if (!resolvedValues.statusId || statuses.find(status => status.id === resolvedValues.statusId)?.isActive === false) {
      nextErrors.statusId = 'Status is required.'
    }

    const dueDateFormatError = getDateInputFormatError('Due date', resolvedValues.dueDate)

    if (!resolvedValues.dueDate) {
      nextErrors.dueDate = 'Due date is required.'
    } else if (dueDateFormatError) {
      nextErrors.dueDate = dueDateFormatError
    } else {
      const isKeepingExistingPastDueDate = Boolean(
        initialDueDateValue
        && initialDueDateValue < todayDateInputValue
        && resolvedValues.dueDate === initialDueDateValue,
      )
      const dueDateMinError = isKeepingExistingPastDueDate
        ? ''
        : getDateInputMinError('Due date', resolvedValues.dueDate, todayDateInputValue, 'today')

      if (dueDateMinError) {
        nextErrors.dueDate = dueDateMinError
      }
    }

    return nextErrors
  }

  function updateValue(field: keyof TaskFormValues, value: string) {
    setValues(currentValues => ({
      ...currentValues,
      [field]: value,
    }))
    setErrors(currentErrors => ({
      ...currentErrors,
      [field]: undefined,
      form: undefined,
    }))
  }

  function selectAssignee(member: ProjectMember) {
    const nextLabel = getProjectMemberLabel(member)
    setValues(currentValues => ({
      ...currentValues,
      assigneeUserId: member.userId,
    }))
    setSelectedAssigneeLabel(nextLabel)
    setAssigneeSearch('')
    setIsAssigneeListOpen(false)
    setErrors(currentErrors => ({
      ...currentErrors,
      form: undefined,
    }))
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (savingBlocked) return
    if (reviewRequired) {
      await reviewUpdates()
      return
    }
    setHasSubmitted(true)

    const nextErrors = validateForm()
    if (Object.keys(nextErrors).length > 0) {
      setErrors(nextErrors)
      return
    }

    setErrors({})

    try {
      await onSubmit(resolvedValues, baseline ?? undefined)
    } catch (error) {
      if (baseline) {
        if (error instanceof MissingTaskUpdateError || (error instanceof ApiError && [403, 404].includes(error.status))) setUnavailable(true)
        if (error instanceof MissingTaskUpdateError || getTaskMutationRecovery(error) !== 'none') setNeedsReview(true)
        if (error instanceof StaleTaskUpdateError || error instanceof PartialTaskUpdateError
          || error instanceof TaskWorkspaceRecoveryError || error instanceof InactiveTaskFormStateError || isTaskConcurrencyError(error)) setNeedsReview(true)
      }
      setErrors({
        form: error instanceof Error && !(error instanceof ApiError)
          ? error.message
          : toReadableTaskMutationError(error, `Unable to ${initialTask ? 'update' : 'create'} task. Please try again.`),
      })
    }
  }

  const form = (
    <form
      id={variant === 'drawer' ? 'task-drawer-edit-form' : undefined}
      className={variant === 'drawer'
        ? 'board-drawer-form task-form task-drawer-form'
        : 'login-form project-form task-form'}
      noValidate
      onSubmit={handleSubmit}
    >
      {hasSubmitted && errors.form ? (
        <p className="form-error" role="alert">
          {errors.form}
        </p>
      ) : null}

      <section className={variant === 'drawer'
        ? 'project-drawer-card project-drawer-description-card board-drawer-edit-card task-form-primary-fields'
        : 'task-form-primary-fields'}>
      <div className="form-field">
        <label htmlFor="task-title">Task title</label>
        <input
          id="task-title"
          type="text"
          name="title"
          value={values.title}
          maxLength={BOARD_TASK_TITLE_MAX_LENGTH}
          disabled={isSaving}
          aria-invalid={Boolean(errors.title)}
          aria-describedby={errors.title ? 'task-title-error' : undefined}
          onChange={(event) => updateValue('title', event.target.value)}
        />
        {errors.title ? <p id="task-title-error" className="field-error">{errors.title}</p> : null}
      </div>

      <div className="form-field">
        <label htmlFor="task-description">Description</label>
        <MarkdownEditor
          id="task-description"
          name="description"
          value={values.description}
          maxLength={BOARD_TASK_DESCRIPTION_MAX_LENGTH}
          disabled={isSaving}
          aria-invalid={Boolean(errors.description)}
          aria-describedby={errors.description ? 'task-description-error' : undefined}
          onChange={(event) => updateValue('description', event.target.value)}
        />
        {errors.description ? <p id="task-description-error" className="field-error">{errors.description}</p> : null}
      </div>
      </section>

      <div className={variant === 'drawer'
        ? 'project-drawer-card task-drawer-edit-grid task-form-details-fields'
        : 'task-form-details-fields'}>
      <div className="task-form-grid">
        <div className="form-field">
          <label htmlFor="task-column">Column</label>
          <TaskSelectDropdown
            id="task-column"
            value={selectedColumnId}
            options={columnOptions}
            emptyLabel="No columns available"
            listLabel="Task columns"
            disabled={isSaving}
            hasError={Boolean(errors.columnId)}
            describedBy={errors.columnId ? 'task-column-error' : undefined}
            onChange={(columnId) => updateValue('columnId', columnId)}
          />
          {errors.columnId ? <p id="task-column-error" className="field-error">{errors.columnId}</p> : null}
        </div>

        <div className="form-field">
          <label htmlFor="task-status">Status</label>
          <TaskSelectDropdown
            id="task-status"
            value={selectedStatusId}
            options={statusOptions}
            emptyLabel="No statuses available"
            listLabel="Task statuses"
            disabled={isSaving}
            hasError={Boolean(errors.statusId)}
            describedBy={errors.statusId ? 'task-status-error' : undefined}
            onChange={(statusId) => updateValue('statusId', statusId)}
          />
          {errors.statusId ? <p id="task-status-error" className="field-error">{errors.statusId}</p> : null}
        </div>
      </div>

      <div className="task-form-grid">
        <div className="form-field">
          <label htmlFor="task-due-date">Due date</label>
          <input
            id="task-due-date"
            type="date"
            name="dueDate"
            value={values.dueDate}
            min={minimumDueDate}
            disabled={isSaving}
            aria-invalid={Boolean(errors.dueDate)}
            aria-describedby={errors.dueDate ? 'task-due-date-error' : undefined}
            onChange={(event) => updateValue('dueDate', event.target.value)}
          />
          {errors.dueDate ? <p id="task-due-date-error" className="field-error">{errors.dueDate}</p> : null}
        </div>

        <div className="form-field">
          <label htmlFor="task-assignee-search">Assignee</label>
          <div className="task-assignee-picker">
            <input
              id="task-assignee-search"
              type="search"
              role="combobox"
              name="assigneeSearch"
              value={assigneeSearch || selectedAssigneeLabel}
              disabled={isSaving}
              autoComplete="off"
              aria-autocomplete="list"
              aria-expanded={isAssigneeListOpen}
              aria-controls="task-assignee-options"
              aria-describedby={assigneeLoadError ? 'task-assignee-error' : undefined}
              placeholder="Search active members"
              onBlur={() => window.setTimeout(() => setIsAssigneeListOpen(false), 120)}
              onChange={(event) => {
                setAssigneeSearch(event.target.value)
                setSelectedAssigneeLabel('')
                setValues(currentValues => ({ ...currentValues, assigneeUserId: '' }))
                setIsAssigneeListOpen(true)
              }}
              onFocus={() => setIsAssigneeListOpen(true)}
              onKeyDown={(event) => {
                if (event.key === 'Escape' && isAssigneeListOpen) {
                  event.preventDefault()
                  event.stopPropagation()
                  setIsAssigneeListOpen(false)
                }
              }}
            />
            {isAssigneeListOpen ? (
              <div id="task-assignee-options" className="task-assignee-options" role="listbox" aria-label="Active project members">
                {isLoadingAssignees ? <p className="task-assignee-option-note"><LoadingIndicator label="Loading members..." /></p>
                  : assigneeLoadError ? <p id="task-assignee-error" className="task-assignee-option-note task-assignee-option-error">{assigneeLoadError}</p>
                    : assigneeOptions.length > 0 ? assigneeOptions.map(member => (
                      <button key={member.userId} type="button" className="task-assignee-option" role="option" onMouseDown={(event) => event.preventDefault()} onClick={() => selectAssignee(member)}>
                        <span>{getProjectMemberOptionTitle(member)}</span><small>{member.email}</small>
                      </button>
                    )) : <p className="task-assignee-option-note">No active members match that search.</p>}
              </div>
            ) : null}
          </div>
        </div>
      </div>
      </div>

      {variant === 'modal' ? (
        <div className="form-actions">
          <button type="submit" disabled={isSaving}>{isSaving ? 'Saving...' : initialTask ? 'Save changes' : 'Create task'}</button>
          <button type="button" className="cancel-button" disabled={isSaving} onClick={onClose}>Cancel</button>
        </div>
      ) : null}
    </form>
  )

  if (variant === 'drawer') {
    const changedFields = baseline && review
      ? compareTaskDraft(toTaskDraft(baseline), values, toTaskDraft(review.task)) : []
    const outdatedReview = Boolean(review && (review.revision !== refreshRevision
      || (latestTask && latestTask.version > review.task.version)))
    function displayValue(key: keyof TaskDraft, value: string) {
      if (!value) return '(cleared)'
      if (key === 'description') return <ExpandableTaskDescription value={value} renderMarkdown={false} />
      if (key === 'columnId') return columns.find(column => column.id === value)?.name ?? value
      if (key === 'statusId') return statuses.find(status => status.id === value)?.name ?? value
      if (key === 'assigneeUserId') return assigneeOptions.find(member => member.userId === value)?.displayName
        || (value === review?.task.assigneeUserId ? getTaskAssigneeLabel(review.task)
          : value === baseline?.assigneeUserId ? getTaskAssigneeLabel(baseline) : selectedAssigneeLabel) || value
      return value
    }
    return <section className="task-details-edit-form" aria-label="Edit task">
      {reviewRequired && !isSaving ? <div className="form-error task-review-notice" role="alert">
        <p>This task changed while you were editing.</p>
        <button type="button" className="primary-action-button" disabled={isReviewLoading || isSaving} onClick={() => void reviewUpdates()}>
          {isReviewLoading ? 'Loading updates...' : 'Review updates'}
        </button>
      </div> : null}
      {saveBlocked || unavailable || baseline?.isActive === false ? <p role="alert">Saving is unavailable. The task, board, column, or your permissions may have changed. Your draft is preserved.</p> : null}
      {reviewError ? <p className="form-error" role="alert">{reviewError} Review updates to retry.</p> : null}
      {form}
      {review && baseline ? <div className="modal-backdrop" role="presentation">
        <section ref={reviewDialog} tabIndex={-1} className="create-project-modal task-review-modal" role="dialog" aria-modal="true" aria-labelledby="task-review-title" onKeyDown={handleReviewKeyDown}>
          <div className="modal-header">
            <h2 id="task-review-title">Review task updates</h2>
          </div>
          {outdatedReview ? <p role="alert">Another update arrived. Review updates again before confirming.</p> : null}
          {changedFields.map(field => <fieldset key={field.key}>
            <legend>{field.label}{field.conflict ? ' — conflict' : ''}</legend>
            <dl>
              <div><dt>Original</dt><dd>{displayValue(field.key, field.original)}</dd></div>
              <div><dt>Your draft{field.userChanged ? ' (changed)' : ' (unchanged)'}</dt><dd>{displayValue(field.key, field.draft)}</dd></div>
              <div><dt>Server{field.serverChanged ? ' (changed)' : ' (unchanged)'}</dt><dd>{displayValue(field.key, field.server)}</dd></div>
            </dl>
            {field.conflict ? <div className="task-review-choices">
              <label><input type="radio" name={`merge-${field.key}`} checked={choices[field.key] === 'draft'} onChange={() => setChoices(current => ({ ...current, [field.key]: 'draft' }))} />Keep my {field.label.toLowerCase()}</label>
              <label><input type="radio" name={`merge-${field.key}`} checked={choices[field.key] === 'server'} onChange={() => setChoices(current => ({ ...current, [field.key]: 'server' }))} />Use server {field.label.toLowerCase()}</label>
            </div> : null}
          </fieldset>)}
          {taskServerFields.filter(field => baseline[field.key] !== review.task[field.key]).map(field => <fieldset key={field.key}>
            <legend>{field.label} (server controlled)</legend>
            <dl>
              <div><dt>Original</dt><dd>{String(baseline[field.key] ?? '(cleared)')}</dd></div>
              <div><dt>Server</dt><dd>{String(review.task[field.key] ?? '(cleared)')}</dd></div>
            </dl>
          </fieldset>)}
          {!changedFields.length ? <p>No editable fields changed.</p> : null}
          <div className="form-actions">
            <button type="button" className="primary-action-button" disabled={outdatedReview || changedFields.some(field => field.conflict && !choices[field.key])} onClick={confirmReview}>Apply reviewed updates</button>
            <button type="button" className="cancel-button" onClick={() => setReview(null)}>Keep editing</button>
            {outdatedReview ? <button type="button" className="secondary-button" disabled={isReviewLoading} onClick={() => void reviewUpdates()}>Review updates again</button> : null}
          </div>
        </section>
      </div> : null}
    </section>
  }

  return (
    <div className="modal-backdrop" role="presentation">
      <section
        className="create-project-modal task-form-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="task-form-title"
      >
        <div className="modal-header">
          <div>
            <p className="eyebrow">Board tasks</p>
            <h2 id="task-form-title">{initialTask ? 'Edit task' : 'Create task'}</h2>
          </div>
        </div>

        {form}
        {/* The shared form is rendered inline in the task drawer when editing. */}
      </section>
    </div>
  )
}

function StatusManagementModal({
  actionError,
  actionMessage,
  addedStatusId,
  canManageStatuses,
  closingDeletedStatusId,
  deletingStatus,
  deleteStatusError,
  editingStatus,
  isDeleting,
  isRefreshing,
  isRefreshRequired,
  isSaving,
  isUpdatingLifecycle,
  removingDeletedStatusId,
  onCancelDelete,
  onCancelEdit,
  onClose,
  onConfirmDelete,
  onDelete,
  onActiveState,
  onReorder,
  onEdit,
  onRefresh,
  onSubmit,
  statuses,
}: {
  actionError: string
  actionMessage: string
  addedStatusId: string | null
  canManageStatuses: boolean
  closingDeletedStatusId: string | null
  deletingStatus: BoardStatus | null
  deleteStatusError: string
  editingStatus: BoardStatus | null
  isDeleting: boolean
  isRefreshing: boolean
  isRefreshRequired: boolean
  isSaving: boolean
  isUpdatingLifecycle: boolean
  removingDeletedStatusId: string | null
  onCancelDelete: () => void
  onCancelEdit: () => void
  onClose: () => void
  onConfirmDelete: () => Promise<void>
  onDelete: (status: BoardStatus) => void
  onActiveState: (status: BoardStatus) => Promise<void>
  onReorder: (status: BoardStatus, order: number) => Promise<void>
  onEdit: (status: BoardStatus) => void
  onRefresh: () => Promise<void>
  onSubmit: (name: string, outcome: StatusOutcome) => Promise<void>
  statuses: BoardStatus[]
}) {
  const [name, setName] = useState(editingStatus?.name ?? '')
  const [outcome, setOutcome] = useState<StatusOutcome>(editingStatus?.outcome ?? 'None')
  const [nameError, setNameError] = useState('')
  const [formError, setFormError] = useState('')
  const isEditing = Boolean(editingStatus)
  const [isCreatingStatus, setIsCreatingStatus] = useState(statuses.length === 0 || isEditing)
  const [isClosingStatusForm, setIsClosingStatusForm] = useState(false)
  const closeStatusFormTimeoutRef = useRef<number | null>(null)
  const isStatusFormVisible = isCreatingStatus || isEditing || isClosingStatusForm
  const shouldShowStatusForm = canManageStatuses && (isStatusFormVisible || statuses.length === 0)
  const isCompactCreateAvailable = canManageStatuses && (!shouldShowStatusForm || isClosingStatusForm)
  const isStatusMutationBlocked = isUpdatingLifecycle || isRefreshRequired

  const clearCloseStatusFormTimeout = useCallback(() => {
    if (closeStatusFormTimeoutRef.current !== null) {
      window.clearTimeout(closeStatusFormTimeoutRef.current)
      closeStatusFormTimeoutRef.current = null
    }
  }, [])

  useEffect(() => {
    return clearCloseStatusFormTimeout
  }, [clearCloseStatusFormTimeout])

  function closeCreateStatusForm() {
    clearCloseStatusFormTimeout()
    setIsClosingStatusForm(true)
    closeStatusFormTimeoutRef.current = window.setTimeout(() => {
      setIsCreatingStatus(false)
      setIsClosingStatusForm(false)
      closeStatusFormTimeoutRef.current = null
    }, STATUS_ROW_ANIMATION_MS)
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (!canManageStatuses) {
      setFormError('Statuses cannot be modified for this board.')
      return
    }

    const nextNameError = getStatusNameError(name, statuses, editingStatus?.id)
    if (nextNameError) {
      setNameError(nextNameError)
      return
    }

    setNameError('')
    setFormError('')

    try {
      await onSubmit(name.trim(), outcome)
      setName('')
      setOutcome('None')
      if (isEditing) {
        setIsCreatingStatus(false)
        setIsClosingStatusForm(false)
      } else {
        closeCreateStatusForm()
      }
    } catch (error) {
      setFormError(toReadableStatusMutationError(error, `Unable to ${isEditing ? 'update' : 'create'} status. Please try again.`))
    }
  }

  return (
    <div className="modal-backdrop" role="presentation">
      <section
        className="create-project-modal status-management-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="status-management-title"
      >
        <div className="modal-header">
          <div>
            <p id="status-management-title" className="eyebrow status-management-title">
              Board statuses
            </p>
          </div>
          <button
            type="button"
            className="project-drawer-close"
            aria-label="Close status management"
            title="Close status management"
            disabled={isSaving || isDeleting || isRefreshing || isUpdatingLifecycle || isRefreshRequired}
            onClick={onClose}
          >
            <CloseModalIcon />
          </button>
        </div>

        {actionMessage ? (
          <p className="toast-notification status-management-notification" role="status">
            {actionMessage}
          </p>
        ) : null}

        {actionError ? (
          <div className="form-error status-management-error" role="alert">
            {actionError}
            <button type="button" className="secondary-button" disabled={isRefreshing} onClick={() => void onRefresh()}>
              {isRefreshing ? 'Refreshing...' : 'Refresh statuses'}
            </button>
          </div>
        ) : null}

        <section
          className={[
            'status-management-add-section',
            shouldShowStatusForm ? 'is-expanded' : 'is-compact',
            isClosingStatusForm ? 'is-closing' : '',
          ].filter(Boolean).join(' ')}
          aria-labelledby={shouldShowStatusForm ? 'status-add-section-title' : undefined}
        >
          {canManageStatuses ? (
            <div
              className={[
                'status-management-compact-create',
                isCompactCreateAvailable ? '' : 'is-hidden',
                isClosingStatusForm ? 'is-returning' : '',
              ].filter(Boolean).join(' ')}
              aria-hidden={!isCompactCreateAvailable}
            >
              <button
                type="button"
                className="secondary-button"
                disabled={isSaving || isDeleting || isStatusMutationBlocked || !isCompactCreateAvailable}
                onClick={() => {
                  setName('')
                  setOutcome('None')
                  setNameError('')
                  setFormError('')
                  clearCloseStatusFormTimeout()
                  setIsClosingStatusForm(false)
                  setIsCreatingStatus(true)
                }}
              >
                Add status
              </button>
            </div>
          ) : null}

          {shouldShowStatusForm ? (
            <div className={`status-management-form-panel${isClosingStatusForm ? ' is-closing' : ''}`}>
              <div className="status-management-form-panel-content">
                <h3 id="status-add-section-title">{isEditing ? 'Edit status' : 'Add status'}</h3>
                <form className="login-form project-form status-management-form" noValidate onSubmit={handleSubmit}>
                  {formError ? (
                    <p className="form-error" role="alert">
                      {formError}
                    </p>
                  ) : null}

                  <div className="form-field">
                    <label htmlFor="status-name">Status name</label>
                    <input
                      id="status-name"
                      type="text"
                      name="name"
                      value={name}
                      maxLength={BOARD_STATUS_NAME_MAX_LENGTH}
                      disabled={isSaving || isDeleting || isStatusMutationBlocked}
                      aria-invalid={Boolean(nameError)}
                      aria-describedby={nameError ? 'status-name-error' : undefined}
                      onChange={(event) => {
                        setName(event.target.value)
                        setNameError('')
                        setFormError('')
                      }}
                    />
                    {nameError ? (
                      <p id="status-name-error" className="field-error">
                        {nameError}
                      </p>
                    ) : null}
                  </div>

                  <div className="form-field">
                    <label htmlFor="status-outcome">Outcome</label>
                    <select id="status-outcome" value={outcome}
                      disabled={isSaving || isDeleting || isStatusMutationBlocked}
                      onChange={event => setOutcome(event.target.value as StatusOutcome)}>
                      <option value="None">None (nonterminal)</option>
                      <option value="Completed">Completed</option>
                      <option value="Cancelled">Cancelled</option>
                      <option value="Rejected">Rejected</option>
                    </select>
                    <p className="field-hint">Changing the outcome updates all tasks using this status.</p>
                  </div>

                  <div className="form-actions">
                    <button type="submit" disabled={isSaving || isDeleting || isStatusMutationBlocked}>
                      {isSaving ? 'Saving...' : isEditing ? 'Update status' : 'Create status'}
                    </button>
                    {isEditing ? (
                      <button
                        type="button"
                        className="cancel-button"
                        disabled={isSaving || isDeleting || isStatusMutationBlocked}
                        onClick={() => {
                          setName('')
                          setOutcome('None')
                          setNameError('')
                          setFormError('')
                          setIsCreatingStatus(false)
                          setIsClosingStatusForm(false)
                          onCancelEdit()
                        }}
                      >
                        Cancel edit
                      </button>
                    ) : statuses.length > 0 ? (
                      <button
                        type="button"
                        className="cancel-button"
                        disabled={isSaving || isDeleting || isStatusMutationBlocked}
                        onClick={() => {
                          setName('')
                          setOutcome('None')
                          setNameError('')
                          setFormError('')
                          closeCreateStatusForm()
                        }}
                      >
                        Cancel
                      </button>
                    ) : null}
                  </div>
                </form>
              </div>
            </div>
          ) : !canManageStatuses ? (
            <p className="member-action-hint">This board is read-only for your account.</p>
          ) : null}
        </section>

        <section className="status-management-section" aria-labelledby="status-list-section-title">
          <h3 id="status-list-section-title">Status list</h3>
          <div className="status-management-list" role="list" aria-label="Task statuses">
            {statuses.length > 0 ? (
              statuses.map((status, index) => {
                const isAddedStatus = addedStatusId === status.id
                const isClosingDeletedStatus = closingDeletedStatusId === status.id
                const isRemovingDeletedStatus = removingDeletedStatusId === status.id
                const isDeletingThisStatus = deletingStatus?.id === status.id || isClosingDeletedStatus
                const isReorderingDisabled = !canManageStatuses || isSaving || isDeleting || isStatusMutationBlocked
                  || Boolean(editingStatus) || Boolean(deletingStatus)

                return (
                  <article
                    className={[
                      'status-management-item',
                      isAddedStatus ? 'is-adding' : '',
                      isDeletingThisStatus ? 'is-pending-delete' : '',
                      isRemovingDeletedStatus ? 'is-removing' : '',
                    ].filter(Boolean).join(' ')}
                    role="listitem"
                    key={status.id}
                  >
                    <div className="status-management-summary">
                      <strong>{status.name}</strong>
                      <div className="status-management-badges">
                        {isTerminalOutcome(status.outcome) ? <span className="member-badge">{getOutcomeLabel(status.outcome)}</span> : null}
                        <span className="member-badge">{status.isActive === false ? 'Inactive' : 'Active'}</span>
                      </div>
                    </div>
                    <div className="status-management-actions" aria-label={`${status.name} status actions`}>
                      <ColumnIconButton
                        disabled={isReorderingDisabled || index === 0}
                        label="Move up"
                        onClick={() => void onReorder(status, index)}
                      >
                        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true">
                          <path d="m6 14 6-6 6 6" />
                        </svg>
                      </ColumnIconButton>
                      <ColumnIconButton
                        disabled={isReorderingDisabled || index === statuses.length - 1}
                        label="Move down"
                        onClick={() => void onReorder(status, index + 2)}
                      >
                        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true">
                          <path d="m6 10 6 6 6-6" />
                        </svg>
                      </ColumnIconButton>
                      <ColumnIconButton
                        disabled={!canManageStatuses || isSaving || isDeleting || isStatusMutationBlocked}
                        label="Edit"
                        onClick={() => {
                          setName(status.name)
                          setOutcome(status.outcome ?? 'None')
                          setNameError('')
                          setFormError('')
                          clearCloseStatusFormTimeout()
                          setIsClosingStatusForm(false)
                          setIsCreatingStatus(true)
                          onEdit(status)
                        }}
                      >
                        <EditColumnIcon />
                      </ColumnIconButton>
                      <ColumnIconButton
                        className={`lifecycle-action-${status.isActive === false ? 'reactivate' : 'deactivate'}`}
                        disabled={!canManageStatuses || isSaving || isDeleting || isStatusMutationBlocked || Boolean(editingStatus) || Boolean(deletingStatus)}
                        label={status.isActive === false ? 'Reactivate' : 'Deactivate'}
                        onClick={() => void onActiveState(status)}
                      >
                        <LifecycleIcon action={status.isActive === false ? 'reactivate' : 'deactivate'} />
                      </ColumnIconButton>
                      {status.isActive === false ? (
                      <ColumnIconButton
                        className="board-column-icon-action-danger"
                        disabled={!canManageStatuses || isSaving || isDeleting || isStatusMutationBlocked}
                        label="Delete"
                        onClick={() => {
                          setName('')
                          setOutcome('None')
                          setNameError('')
                          setFormError('')
                          clearCloseStatusFormTimeout()
                          setIsClosingStatusForm(false)
                          setIsCreatingStatus(false)
                          onCancelEdit()
                          onDelete(status)
                        }}
                      >
                        <DeleteColumnIcon />
                      </ColumnIconButton>
                      ) : null}
                    </div>
                    {isDeletingThisStatus ? (
                      <section
                        className={`status-delete-panel${isClosingDeletedStatus ? ' is-closing' : ''}`}
                        role="alertdialog"
                        aria-modal="false"
                        aria-labelledby={`status-delete-title-${status.id}`}
                      >
                        <div className="status-delete-panel-content">
                          <div>
                            <h3 id={`status-delete-title-${status.id}`}>Are you sure?</h3>
                            <p>
                              Permanently delete <strong>{status.name}</strong>? This process is irreversible and is only allowed when no tasks use the inactive status.
                            </p>
                          </div>
                          {deleteStatusError ? (
                            <p className="form-error" role="alert">
                              {deleteStatusError}
                            </p>
                          ) : null}
                          <div className="form-actions">
                            <button type="button" className="danger-button" disabled={isDeleting || isStatusMutationBlocked} onClick={() => void onConfirmDelete()}>
                              {isDeleting ? 'Deleting...' : 'Delete status'}
                            </button>
                            <button type="button" className="cancel-button" disabled={isDeleting || isStatusMutationBlocked} onClick={onCancelDelete}>
                              Cancel
                            </button>
                          </div>
                        </div>
                      </section>
                    ) : null}
                  </article>
                )
              })
            ) : (
              <p className="status-management-empty">No statuses configured for this board.</p>
            )}
          </div>
        </section>

      </section>
    </div>
  )
}

function TaskDetailsDrawer({
  boardId,
  canEdit,
  columns,
  columnRefreshError,
  isColumnRefreshRequired,
  isRefreshingColumns,
  onClose,
  onEditStart,
  onActiveState,
  onDelete,
  onRefreshColumns,
  isSaving,
  onSubmit,
  projectId,
  statuses,
  taskId,
  refreshRevision,
  onDraftDirtyChange,
  onCommentWorkChange,
  commentRefreshRevision,
}: {
  boardId: string
  canEdit: boolean
  columns: BoardColumnWithTasks[]
  columnRefreshError: string
  isColumnRefreshRequired: boolean
  isRefreshingColumns: boolean
  onClose: () => void
  onEditStart: () => void
  onActiveState: (task: BoardTaskDetails) => Promise<boolean>
  onDelete: (task: BoardTaskDetails) => Promise<boolean>
  onRefreshColumns: () => Promise<boolean>
  isSaving: boolean
  onSubmit: (task: BoardTaskDetails, values: TaskFormValues) => Promise<void>
  projectId: string
  statuses: BoardStatus[]
  taskId: string
  refreshRevision: number
  onDraftDirtyChange: (dirty: boolean) => void
  commentRefreshRevision: number
  onCommentWorkChange: (hasPendingWork: boolean) => void
}) {
  const [isEditing, setIsEditing] = useState(false)
  const [isDraftDirty, setIsDraftDirty] = useState(false)
  const [isTaskSaveBlocked, setIsTaskSaveBlocked] = useState(false)
  const commentWorkPendingRef = useRef(false)
  const handleCommentWorkChange = useCallback((hasPendingWork: boolean) => {
    commentWorkPendingRef.current = hasPendingWork
    onCommentWorkChange(hasPendingWork)
  }, [onCommentWorkChange])
  useEffect(() => {
    onDraftDirtyChange(isDraftDirty && isEditing)
    return () => onDraftDirtyChange(false)
  }, [isDraftDirty, isEditing, onDraftDirtyChange])
  const confirmDiscardDraft = useCallback(
    () => !isEditing || !isDraftDirty || window.confirm('Discard unsaved task changes?'),
    [isDraftDirty, isEditing],
  )
  const closeDrawer = useCallback(() => {
    if (!confirmDiscardDraft()) return
    if (commentWorkPendingRef.current && !window.confirm('Discard unsaved comment changes?')) return
    onClose()
  }, [confirmDiscardDraft, onClose])
  const [editSessionId, setEditSessionId] = useState(0)
  const [editRecoveryError, setEditRecoveryError] = useState('')
  const [didAttemptColumnRefresh, setDidAttemptColumnRefresh] = useState(false)
  const [isDeleteConfirming, setIsDeleteConfirming] = useState(false)
  const [didDeleteTask, setDidDeleteTask] = useState(false)
  const [didUpdateTaskState, setDidUpdateTaskState] = useState(false)
  const [isUpdatingTaskState, setIsUpdatingTaskState] = useState(false)
  const [isPermanentlyDeletingTask, setIsPermanentlyDeletingTask] = useState(false)
  const [isRefreshingTaskDetails, setIsRefreshingTaskDetails] = useState(false)
  const taskStateRequestPendingRef = useRef(false)
  const taskDeleteRequestPendingRef = useRef(false)
  const isTaskActionPending = isUpdatingTaskState || isPermanentlyDeletingTask
  const loadTask = useCallback(() => getBoardTask(boardId, taskId), [boardId, taskId])
  const [commentsReady, setCommentsReady] = useState(false)
  const handleTaskLoaded = useCallback(() => setCommentsReady(true), [])
  const { data: task, error, isLoading, reload, reset: resetTask } = useRequestQuery<BoardTaskDetails>({
    getErrorMessage: toReadableTaskDetailsError,
    load: loadTask,
    onSuccess: handleTaskLoaded,
  })
  const isTaskMutationBlocked = isTaskActionPending || isColumnRefreshRequired || isLoading || Boolean(error)
  const lastRefreshRevision = useRef(refreshRevision)
  useEffect(() => {
    // Keep the editor mounted with its original version while the user has a draft.
    if (isEditing || isSaving || isTaskActionPending || lastRefreshRevision.current === refreshRevision) return
    lastRefreshRevision.current = refreshRevision
    void reload({ preserveData: true })
  }, [isEditing, isSaving, isTaskActionPending, refreshRevision, reload])
  let latestVisibleTask: BoardTask | undefined
  for (const column of columns) {
    latestVisibleTask = column.tasks.find(item => item.id === taskId)
    if (latestVisibleTask) break
  }
  const columnName = columns.find(column => column.id === task?.columnId)?.name ?? 'Column unavailable'
  const isCurrentColumnActive = columns.find(column => column.id === task?.columnId)?.isActive !== false
  const isCurrentStatusActive = statuses.find(status => status.id === task?.statusId)?.isActive !== false
  const isTaskEditing = isEditing
  const taskReactivationUnavailableMessage = task?.isActive === false
    ? !isCurrentColumnActive
      ? 'This task cannot be reactivated until its column is active.'
      : !isCurrentStatusActive
        ? 'This task cannot be reactivated until its status is active.'
        : ''
    : ''

  useEffect(() => {
    function handleTaskDetailsKeyDown(event: globalThis.KeyboardEvent) {
      if (event.key !== 'Escape' || isSaving || isTaskActionPending) return

      event.preventDefault()
      closeDrawer()
    }

    document.addEventListener('keydown', handleTaskDetailsKeyDown)
    return () => document.removeEventListener('keydown', handleTaskDetailsKeyDown)
  }, [isSaving, isTaskActionPending, closeDrawer])

  async function handleEditSubmit(values: TaskFormValues, baseline?: BoardTaskDetails) {
    if (!task) return

    if (!canEdit || isTaskMutationBlocked) throw new Error('Task changes cannot be saved in the current board state.')
    await onSubmit(baseline ?? task, values)
    setIsDraftDirty(false)
    setIsEditing(false)
    await reload()
  }

  async function handleDrawerRefreshColumns() {
    const didRefreshColumns = await onRefreshColumns()
    if (didRefreshColumns) {
      if (didDeleteTask) {
        onClose()
        return
      }

      if (didUpdateTaskState) {
        await reload()
        setDidUpdateTaskState(false)
      }

      setEditRecoveryError('')
      setDidAttemptColumnRefresh(false)
    } else {
      setDidAttemptColumnRefresh(true)
    }
  }

  async function handleTaskActiveState() {
    if (!task || isTaskMutationBlocked || taskStateRequestPendingRef.current || taskReactivationUnavailableMessage) return
    taskStateRequestPendingRef.current = true
    setIsUpdatingTaskState(true)

    try {
      const didRefreshColumns = await onActiveState(task)
      setIsEditing(false)
      setIsDeleteConfirming(false)
      if (didRefreshColumns) {
        setEditRecoveryError('')
        await reload()
      } else {
        setDidUpdateTaskState(true)
        setEditRecoveryError(`Task ${task.isActive === false ? 'reactivated' : 'deactivated'}. Refresh columns to see the latest board state.`)
      }
    } catch (error) {
      setEditRecoveryError(toReadableTaskMutationError(error, 'Unable to change task state. Please try again.'))
      await reload()
    } finally {
      taskStateRequestPendingRef.current = false
      setIsUpdatingTaskState(false)
    }
  }

  async function handleTaskDelete() {
    if (!task || isTaskMutationBlocked || taskDeleteRequestPendingRef.current) return
    taskDeleteRequestPendingRef.current = true
    setIsPermanentlyDeletingTask(true)

    try {
      const didRefreshColumns = await onDelete(task)
      if (!didRefreshColumns) {
        setIsDeleteConfirming(false)
        setDidDeleteTask(true)
        setEditRecoveryError('Task permanently deleted. Refresh columns to see the latest board state.')
      }
    } catch (error) {
      const didRefreshTask = await reload()
      setIsDeleteConfirming(false)
      setEditRecoveryError(didRefreshTask ? toReadableTaskMutationError(error, 'Unable to permanently delete task. Please try again.') : '')
    } finally {
      taskDeleteRequestPendingRef.current = false
      setIsPermanentlyDeletingTask(false)
    }
  }

  async function handleTaskDetailsRefresh() {
    setIsRefreshingTaskDetails(true)
    if (await reload()) setEditRecoveryError('')
    setIsRefreshingTaskDetails(false)
  }

  const drawerRefreshError = didAttemptColumnRefresh ? columnRefreshError : ''

  return (
    <div className="project-drawer-backdrop task-details-drawer-backdrop" role="presentation">
      <aside className="project-details-drawer board-details-drawer task-details-drawer" role="dialog" aria-modal="true" aria-labelledby="task-details-title">
        <header className="project-drawer-header task-details-drawer-header">
          <div>
            <h2 id="task-details-title">{isTaskEditing ? 'Edit task' : task?.title ?? (error ? 'Task unavailable' : 'Loading task...')}</h2>
          </div>
        </header>

        <div className="board-drawer-body">
          <nav className="board-drawer-action-rail" aria-label="Task actions">
            {task && <>
              {canEdit || isEditing ? (
                <>
                  {isTaskEditing ? (
                    <>
                      <button
                        key="confirm-task-edit"
                        type="submit"
                        form="task-drawer-edit-form"
                        className="project-side-action board-rail-confirm-action"
                        aria-label="Confirm task changes"
                        title="Confirm task changes"
                        disabled={isSaving || isTaskMutationBlocked || isTaskSaveBlocked}
                      >
                        <ConfirmActionIcon />
                      </button>
                      <button
                        key="cancel-task-edit"
                        type="button"
                        className="project-side-action board-rail-cancel-action"
                        aria-label="Cancel task changes"
                        title="Cancel task changes"
                        disabled={isSaving}
                        onClick={() => { if (confirmDiscardDraft()) setIsEditing(false) }}
                      >
                        <CancelActionIcon />
                      </button>
                    </>
                  ) : task.isActive !== false ? (
                    <>
                    {isCurrentColumnActive ? (
                    <button
                      key="start-task-edit"
                      type="button"
                      className="project-side-action"
                      aria-label="Edit task"
                      title="Edit task"
                      disabled={isTaskMutationBlocked || didUpdateTaskState || didDeleteTask}
                      onClick={(event) => {
                        if (isTaskMutationBlocked || didUpdateTaskState || didDeleteTask) return
                        event.preventDefault()
                        event.stopPropagation()
                        onEditStart()
                        setEditRecoveryError('')
                        setDidAttemptColumnRefresh(false)
                        setEditSessionId(currentSessionId => currentSessionId + 1)
                        setIsEditing(true)
                      }}
                    >
                      <EditColumnIcon />
                    </button>
                    ) : null}
                    <button type="button" className="project-side-action lifecycle-action-deactivate" aria-label="Deactivate task" title="Deactivate task" disabled={isTaskMutationBlocked} onClick={() => void handleTaskActiveState()}>
                      <LifecycleIcon action="deactivate" />
                    </button>
                    </>
                  ) : (
                    <>
                      <button type="button" className="project-side-action lifecycle-action-reactivate" aria-label="Reactivate task" title={taskReactivationUnavailableMessage || 'Reactivate task'} disabled={isTaskMutationBlocked || Boolean(taskReactivationUnavailableMessage)} onClick={() => void handleTaskActiveState()}>
                        <LifecycleIcon action="reactivate" />
                      </button>
                      <button type="button" className="project-side-action project-side-action-danger" aria-label="Permanently delete task" title="Permanently delete task" disabled={isTaskMutationBlocked} onClick={() => setIsDeleteConfirming(true)}>
                        <DeleteColumnIcon />
                      </button>
                    </>
                  )}
                </>
              ) : null}
              {canEdit || isEditing ? <span className="project-side-action-separator" aria-hidden="true" /> : null}
              <ActivityHistoryAction resource={{ type: 'task', boardId, taskId }} />
            </>}
            <DrawerReturnAction label="Close task details" onReturn={closeDrawer} disabled={isSaving || isTaskActionPending} />
          </nav>

          <div className="task-details-drawer-content has-action-rail">
            {task && isDeleteConfirming ? (
              <section className="form-error" role="alertdialog" aria-label="Permanently delete task">
                <p>Permanently delete <strong>{task.title}</strong>? This process is irreversible.</p>
                <p>Tasks with comments, replies, or significant activity history cannot be permanently deleted.</p>
                <div className="form-actions">
                  <button type="button" className="danger-button" disabled={isTaskMutationBlocked} onClick={() => void handleTaskDelete()}>
                    {isPermanentlyDeletingTask ? 'Deleting...' : 'Delete permanently'}
                  </button>
                  <button type="button" className="cancel-button" disabled={isTaskActionPending} onClick={() => setIsDeleteConfirming(false)}>Cancel</button>
                </div>
              </section>
            ) : null}
            {taskReactivationUnavailableMessage ? (
              <p className="member-action-hint" role="note">{taskReactivationUnavailableMessage}</p>
            ) : null}
            {drawerRefreshError || (task && error) || editRecoveryError || isColumnRefreshRequired || isRefreshingTaskDetails ? (
              <div className="form-error" role="alert">
                {drawerRefreshError || error || editRecoveryError || (isRefreshingTaskDetails ? 'Refreshing task details...' : 'Board columns may be out of date. Refresh columns before editing task details.')}
                {task && (error || isRefreshingTaskDetails) ? (
                  <button type="button" className="secondary-button" disabled={isLoading} onClick={() => void handleTaskDetailsRefresh()}>
                    {isRefreshingTaskDetails ? 'Refreshing task...' : 'Refresh task'}
                  </button>
                ) : null}
                {isColumnRefreshRequired ? (
                  <button type="button" className="secondary-button" disabled={isRefreshingColumns} onClick={() => void handleDrawerRefreshColumns()}>
                    {isRefreshingColumns ? 'Refreshing...' : 'Refresh columns'}
                  </button>
                ) : null}
              </div>
            ) : null}
            {isLoading && !task ? (
              <LoadingState title="Loading task" message="Getting full task information." />
            ) : error && !task ? (
              <ErrorState title="Task unavailable" message={error} action={<button type="button" onClick={() => void reload()}>Try again</button>} />
            ) : task && isTaskEditing ? (
              <>
                <TaskFormModal
                  key={`${task.id}:${editSessionId}`}
                  columns={columns}
                  initialColumnId={task.columnId}
                  initialTask={task}
                  isSaving={isSaving}
                  latestTask={latestVisibleTask}
                  refreshRevision={refreshRevision}
                  saveBlocked={!canEdit || isTaskMutationBlocked || latestVisibleTask?.isActive === false}
                  onDirtyChange={setIsDraftDirty}
                  onSaveBlockedChange={setIsTaskSaveBlocked}
                  onReviewLoaded={resetTask}
                  onClose={() => { if (confirmDiscardDraft()) setIsEditing(false) }}
                  onSubmit={handleEditSubmit}
                  projectId={projectId}
                  statuses={statuses}
                  variant="drawer"
                />
              </>
            ) : task ? (
              <>
                <section className="task-details-section task-details-description-section" aria-label="Description">
                  <ExpandableTaskDescription key={task.id} value={task.description || 'No description provided.'} />
                </section>
                <section className="task-details-section task-details-facts-section" aria-label="Task information">
                  <dl className="project-drawer-facts task-details-facts">
                    <div><dt>Status</dt><dd>{getTaskStatusName(task, statuses)}</dd></div>
                    <div><dt>Column</dt><dd>{columnName}</dd></div>
                    <div><dt>Assignee</dt><dd>{getTaskAssigneeLabel(task)}</dd></div>
                    <div><dt>Outcome</dt><dd>{getOutcomeLabel(task.outcome)}</dd></div>
                    <div><dt>Finished at</dt><dd>{isTerminalOutcome(task.outcome) && task.finishedAt ? new Date(task.finishedAt).toLocaleString() : '—'}</dd></div>
                    <div><dt>Due date</dt><dd>{formatScheduleDate(task.dueDate)}</dd></div>
                    <div><dt>Created</dt><dd>{formatScheduleDate(task.createdAt)}</dd></div>
                    <div><dt>Updated</dt><dd>{formatScheduleDate(task.updatedAt)}</dd></div>
                  </dl>
                </section>
              </>
            ) : null}
            {/* Keep drafts and pending posts mounted while task content refreshes or switches to editing. */}
            <div hidden={!task || isTaskEditing}>
              {commentsReady ? <TaskComments boardId={boardId} taskId={taskId} syncRevision={commentRefreshRevision} canComment={canEdit && !error && !isLoading && Boolean(task) && task?.isActive !== false} onPendingWorkChange={handleCommentWorkChange} /> : null}
            </div>
          </div>
        </div>
      </aside>
    </div>
  )
}

function BoardTaskCard({
  canMove,
  isDragging,
  onDragEnd,
  onDragStart,
  onOpen,
  statuses,
  task,
}: {
  canMove: boolean
  isDragging: boolean
  onDragEnd: () => void
  onDragStart: (event: DragEvent<HTMLElement>, task: BoardTask) => void
  onOpen: (taskId: string) => void
  statuses: BoardStatus[]
  task: BoardTask
}) {
  const dueDateState = isTerminalOutcome(task.outcome) ? getOutcomeLabel(task.outcome) : getDueDateState(task.dueDate)
  const dueDateStateClass = isTerminalOutcome(task.outcome) ? `is-${task.outcome.toLowerCase()}` : dueDateState === 'Overdue' ? 'is-overdue' : 'is-on-track'
  const formattedDueDate = formatScheduleDate(task.dueDate)
  const assigneeText = getTaskAssigneeLabel(task)
  const statusName = getTaskStatusName(task, statuses)
  const accessibleLabel = `Open ${task.title} details. Status: ${statusName}. ${dueDateState}, due ${formattedDueDate}.`

  return (
    <article
      className={`board-task-card${isDragging ? ' is-dragging' : ''}${task.isActive === false ? ' is-inactive' : ''}`}
      aria-label={task.title}
      draggable={canMove}
      onDragEnd={onDragEnd}
      onDragStart={(event) => onDragStart(event, task)}
    >
      <button type="button" className={`board-task-card-open${isTerminalOutcome(task.outcome) ? ' is-finished' : ''}`} aria-label={accessibleLabel} onClick={() => onOpen(task.id)}>
        <div className="board-task-card-header">
          <h3>{task.title}</h3>
          {task.isActive === false ? <span className="member-badge">Inactive</span> : null}
        </div>

        <div className="board-task-card-details" aria-label={`${task.title} task details`}>
          <div className="board-task-card-badges" aria-label="Task status and schedule">
            <span className="board-task-status-badge" title={statusName}>{statusName}</span>
            <span className={`board-task-due-state ${dueDateStateClass}`} title={`Due ${formattedDueDate}`}>
              <DueDateIcon />
              <span>{isTerminalOutcome(task.outcome) ? getOutcomeLabel(task.outcome) : formattedDueDate}</span>
            </span>
          </div>

          <span className="board-task-card-detail">
            <AssigneeIcon />
            <span>{assigneeText}</span>
          </span>
        </div>
      </button>
    </article>
  )
}

function EmptyColumnTasks({ canAddTask, isColumnActive }: { canAddTask: boolean; isColumnActive: boolean }) {
  const guidance = !isColumnActive
    ? ' This column is inactive and cannot accept tasks.'
    : canAddTask
      ? ' Add a task or move one here to continue the workflow.'
      : ' Tasks moved into this stage will appear here.'

  return (
    <div className="board-task-empty-state" role="status">
      <p>
        <strong>No tasks in this column yet.</strong>
        <span>{guidance}</span>
      </p>
    </div>
  )
}

export function BoardPage() {
  const { projectId, boardId } = useParams()
  const [columnFormMode, setColumnFormMode] = useState<'create' | 'edit' | null>(null)
  const [editingColumn, setEditingColumn] = useState<BoardColumnWithTasks | null>(null)
  const [deletingColumn, setDeletingColumn] = useState<BoardColumnWithTasks | null>(null)
  const [deleteColumnError, setDeleteColumnError] = useState('')
  const [addedColumnId, setAddedColumnId] = useState<string | null>(null)
  const [removingDeletedColumnId, setRemovingDeletedColumnId] = useState<string | null>(null)
  const [columnActionError, setColumnActionError] = useState('')
  const [columnActionMessage, setColumnActionMessage] = useState('')
  const [isColumnRefreshRequired, setIsColumnRefreshRequired] = useState(false)
  const [isRefreshingColumns, setIsRefreshingColumns] = useState(false)
  const [isSavingColumn, setIsSavingColumn] = useState(false)
  const [isDeletingColumn, setIsDeletingColumn] = useState(false)
  const [isUpdatingColumnLifecycle, setIsUpdatingColumnLifecycle] = useState(false)
  const [isStatusManagementOpen, setIsStatusManagementOpen] = useState(false)
  const [editingStatus, setEditingStatus] = useState<BoardStatus | null>(null)
  const [addedStatusId, setAddedStatusId] = useState<string | null>(null)
  const [deletingStatus, setDeletingStatus] = useState<BoardStatus | null>(null)
  const [closingDeletedStatusId, setClosingDeletedStatusId] = useState<string | null>(null)
  const [removingDeletedStatusId, setRemovingDeletedStatusId] = useState<string | null>(null)
  const [statusActionError, setStatusActionError] = useState('')
  const [statusActionMessage, setStatusActionMessage] = useState('')
  const [isStatusRefreshRequired, setIsStatusRefreshRequired] = useState(false)
  const [deleteStatusError, setDeleteStatusError] = useState('')
  const [isRefreshingStatuses, setIsRefreshingStatuses] = useState(false)
  const [isSavingStatus, setIsSavingStatus] = useState(false)
  const [isDeletingStatus, setIsDeletingStatus] = useState(false)
  const [isUpdatingStatusLifecycle, setIsUpdatingStatusLifecycle] = useState(false)
  const [taskFormColumnId, setTaskFormColumnId] = useState<string | null>(null)
  const [taskRefreshRevision, setTaskRefreshRevision] = useState(0)
  const taskDraftDirty = useRef(false)
  const commentWorkPending = useRef(false)
  const confirmDiscardPendingWork = useCallback(() => {
    if (taskDraftDirty.current && !window.confirm('Discard unsaved task changes?')) return false
    if (commentWorkPending.current && !window.confirm('Discard unsaved comment changes?')) return false
    return true
  }, [])
  useEffect(() => subscribeToSignOutRequest(confirmDiscardPendingWork), [confirmDiscardPendingWork])
  const navigationBlocker = useBlocker(() => taskDraftDirty.current || commentWorkPending.current)
  useEffect(() => {
    if (navigationBlocker.state !== 'blocked') return
    if (confirmDiscardPendingWork()) navigationBlocker.proceed()
    else navigationBlocker.reset()
  }, [confirmDiscardPendingWork, navigationBlocker])
  const [taskWorkspaceUnavailable, setTaskWorkspaceUnavailable] = useState(false)
  const [isTaskDrawerPreserved, setIsTaskDrawerPreserved] = useState(false)
  const handleTaskDraftDirtyChange = useCallback((dirty: boolean) => { taskDraftDirty.current = dirty }, [])
  const handleCommentWorkChange = useCallback((hasPendingWork: boolean) => { commentWorkPending.current = hasPendingWork }, [])
  const [commentRefreshRevision, setCommentRefreshRevision] = useState(0)
  const [searchParams, setSearchParams] = useSearchParams()
  const selectedTaskId = searchParams.get('taskId') || null
  const taskSelectionUrl = useRef({ searchParams, setSearchParams })
  useLayoutEffect(() => {
    taskSelectionUrl.current = { searchParams, setSearchParams }
  }, [searchParams, setSearchParams])
  // Keep workspace error callbacks stable so selecting a task does not reload the board.
  const setSelectedTaskId = useCallback((taskId: string | null) => {
    const current = taskSelectionUrl.current
    if ((current.searchParams.get('taskId') || null) === taskId) return
    const nextParams = new URLSearchParams(current.searchParams)
    if (taskId) nextParams.set('taskId', taskId)
    else nextParams.delete('taskId')
    current.setSearchParams(nextParams, { replace: true, preventScrollReset: true })
  }, [])
  const [isSavingTask, setIsSavingTask] = useState(false)
  const [draggingTaskId, setDraggingTaskId] = useState<string | null>(null)
  const [taskDropColumnId, setTaskDropColumnId] = useState<string | null>(null)
  const [movingTaskId, setMovingTaskId] = useState<string | null>(null)
  const [draggingColumnId, setDraggingColumnId] = useState<string | null>(null)
  const [dragOverColumnId, setDragOverColumnId] = useState<string | null>(null)
  const [reorderingColumnId, setReorderingColumnId] = useState<string | null>(null)
  const [columnEdgeScrollDirection, setColumnEdgeScrollDirection] = useState<'left' | 'right' | null>(null)
  const [workspaceColumns, setWorkspaceColumns] = useState<{
    routeKey: string
    columns: BoardColumnWithTasks[]
  }>({ routeKey: '', columns: [] })
  const columnBoardRef = useRef<HTMLElement | null>(null)
  // Workspace and post-mutation refreshes share the same displayed column state.
  const columnRefreshVersion = useRef(0)
  const statusRefreshVersion = useRef(0)
  const statusOutcomeRefreshRequired = useRef(false)
  const latestWorkspaceStatuses = useRef<{ routeKey: string; statuses: BoardStatus[] } | null>(null)
  const workspaceNeedsReload = useRef(true)
  const activeWorkspaceRouteKey = useRef<string | null>(null)
  const latestColumnRefresh = useRef<{
    routeKey: string
    columns: Promise<BoardColumnWithTasks[]>
    superseded: Promise<void>
    supersede: () => void
  } | null>(null)
  const addedColumnTimeoutRef = useRef<number | null>(null)
  const draggingColumnIdRef = useRef<string | null>(null)
  const draggingTaskRef = useRef<BoardTask | null>(null)
  const pendingRealtimeRefreshRoute = useRef<string | null>(null)
  const taskRealtimeRefreshTimeout = useRef<number | null>(null)
  const columnLifecycleRequestPendingRef = useRef(false)
  const statusLifecycleRequestPendingRef = useRef(false)
  const edgeScrollFrameRef = useRef<number | null>(null)
  const edgeScrollDelayRef = useRef<number | null>(null)
  const edgeScrollDelayDirectionRef = useRef<'left' | 'right' | null>(null)
  const edgeScrollDirectionRef = useRef<'left' | 'right' | null>(null)
  const edgeScrollSpeedRef = useRef(0)
  const workspaceRouteKey = `${projectId ?? ''}:${boardId ?? ''}`

  const replaceColumnRefresh = useCallback((refresh: {
    routeKey: string
    columns: Promise<BoardColumnWithTasks[]>
  } | null) => {
    const previousRefresh = latestColumnRefresh.current
    if (refresh) {
      let supersede: () => void = () => {}
      const superseded = new Promise<void>(resolve => { supersede = resolve })
      latestColumnRefresh.current = { ...refresh, superseded, supersede }
    } else {
      latestColumnRefresh.current = null
    }
    previousRefresh?.supersede()
  }, [])

  useEffect(() => {
    activeWorkspaceRouteKey.current = workspaceRouteKey
    window.scrollTo({ top: 0, left: 0, behavior: 'auto' })
    return () => {
      activeWorkspaceRouteKey.current = null
      pendingRealtimeRefreshRoute.current = null
      if (taskRealtimeRefreshTimeout.current !== null) {
        window.clearTimeout(taskRealtimeRefreshTimeout.current)
        taskRealtimeRefreshTimeout.current = null
      }
      draggingTaskRef.current = null
      draggingColumnIdRef.current = null
      setDraggingTaskId(null)
      setDraggingColumnId(null)
      setTaskDropColumnId(null)
      setDragOverColumnId(null)
      columnRefreshVersion.current += 1
      statusRefreshVersion.current += 1
      latestWorkspaceStatuses.current = null
      statusOutcomeRefreshRequired.current = false
      replaceColumnRefresh(null)
      workspaceNeedsReload.current = true
    }
  }, [replaceColumnRefresh, workspaceRouteKey])

  const waitForLatestColumns = useCallback(async (): Promise<BoardColumnWithTasks[] | false> => {
    while (latestColumnRefresh.current?.routeKey === workspaceRouteKey) {
      const latestRefresh = latestColumnRefresh.current
      try {
        const nextColumns = await Promise.race([
          latestRefresh.columns,
          latestRefresh.superseded.then(() => false as const),
        ])
        if (latestRefresh === latestColumnRefresh.current) return nextColumns
      } catch (error) {
        if (latestRefresh === latestColumnRefresh.current) throw error
      }
    }
    return false
  }, [workspaceRouteKey])

  const loadBoardWorkspace = useCallback(async () => {
    if (activeWorkspaceRouteKey.current !== workspaceRouteKey) {
      throw new Error('Board workspace is no longer active.')
    }
    if (!projectId || !boardId) {
      throw new Error('Board route parameters are missing.')
    }

    const refreshVersion = ++columnRefreshVersion.current
    const statusesVersion = ++statusRefreshVersion.current
    const workspaceRequest = getBoardWorkspace(projectId, boardId)
    const columnsRequest = workspaceRequest.then(nextWorkspace => nextWorkspace.columns)
    replaceColumnRefresh({ routeKey: workspaceRouteKey, columns: columnsRequest })
    // The query handles workspace failures; this derived promise may have no waiting local caller.
    void columnsRequest.catch(() => undefined)
    const nextWorkspace = await workspaceRequest
    if (refreshVersion === columnRefreshVersion.current) {
      setWorkspaceColumns({
        routeKey: workspaceRouteKey,
        columns: nextWorkspace.columns,
      })
    }
    if (statusesVersion === statusRefreshVersion.current) {
      latestWorkspaceStatuses.current = { routeKey: workspaceRouteKey, statuses: nextWorkspace.statuses }
    }
    // A newer local status refresh may finish while columns/tasks are still loading.
    return {
      ...nextWorkspace,
      statuses: latestWorkspaceStatuses.current?.routeKey === workspaceRouteKey
        ? latestWorkspaceStatuses.current.statuses
        : nextWorkspace.statuses,
    }
  }, [boardId, projectId, replaceColumnRefresh, workspaceRouteKey])
  const closeBoardEditors = useCallback((isTransientFailure: boolean) => {
    const preserveTaskDrawer = taskDraftDirty.current || (isTransientFailure && commentWorkPending.current)
    setIsTaskDrawerPreserved(preserveTaskDrawer)
    if (!preserveTaskDrawer) {
      // Workspace access loss must close the drawer without a navigation prompt.
      commentWorkPending.current = false
      // Keep the requested task in the URL so a successful retry can restore it.
      if (!isTransientFailure) setSelectedTaskId(null)
    }
    setColumnFormMode(null)
    setEditingColumn(null)
    setTaskFormColumnId(null)
    setEditingStatus(null)
    setDeletingColumn(null)
    setDeletingStatus(null)
    setIsStatusManagementOpen(false)
  }, [setSelectedTaskId])
  const handleWorkspaceUnavailable = useCallback((error?: unknown) => {
    setTaskWorkspaceUnavailable(true)
    workspaceNeedsReload.current = true
    pendingRealtimeRefreshRoute.current = null
    draggingTaskRef.current = null
    draggingColumnIdRef.current = null
    setDraggingTaskId(null)
    setDraggingColumnId(null)
    setTaskDropColumnId(null)
    setDragOverColumnId(null)
    // Preserve comment work for temporary failures; access loss still closes the drawer.
    const isTransientFailure = Boolean(error) && (!(error instanceof ApiError)
      || error.status >= 500 || error.status === 408 || error.status === 429)
    closeBoardEditors(isTransientFailure)
  }, [closeBoardEditors])
  const handleWorkspaceLoaded = useCallback(() => {
    setTaskWorkspaceUnavailable(false)
    workspaceNeedsReload.current = false
  }, [])
  const {
    data: workspace,
    error,
    isLoading,
    reload,
    invalidatePendingRequest,
    setData: setWorkspace,
    setError: setWorkspaceError,
  } = useRequestQuery<BoardWorkspace>({
    clearDataOnLoad: true,
    enabled: Boolean(projectId && boardId),
    getErrorMessage: toReadableBoardWorkspaceError,
    load: loadBoardWorkspace,
    onError: handleWorkspaceUnavailable,
    onSuccess: handleWorkspaceLoaded,
  })
  const board = workspace?.board
  useBoardRealtime(boardId, event => {
    const eventBoardId = 'notification' in event ? event.notification.boardId : event.boardId
    if (activeWorkspaceRouteKey.current !== workspaceRouteKey
      || eventBoardId.toLowerCase() !== boardId?.toLowerCase()
      || ('notification' in event && 'projectId' in event.notification
        && event.notification.projectId.toLowerCase() !== projectId?.toLowerCase())) return
    if (event.reason === 'comments-change') {
      if (event.notification.taskId.toLowerCase() === selectedTaskId?.toLowerCase()) {
        setCommentRefreshRevision(revision => revision + 1)
      }
      return
    }
    if (event.reason === 'reconnected') setCommentRefreshRevision(revision => revision + 1)
    // Partial mutation refreshes must not discard state missed while disconnected.
    // Only an accepted full workspace response clears this requirement.
    if (event.reason === 'reconnected') workspaceNeedsReload.current = true
    if (event.reason !== 'tasks-change' && taskRealtimeRefreshTimeout.current !== null) {
      window.clearTimeout(taskRealtimeRefreshTimeout.current)
      taskRealtimeRefreshTimeout.current = null
    }
    if (event.reason === 'subscription-unavailable') {
      handleWorkspaceUnavailable()
    } else {
      if (draggingTaskRef.current || draggingColumnIdRef.current || movingTaskId || reorderingColumnId) {
        pendingRealtimeRefreshRoute.current = workspaceRouteKey
        return
      }
      if (event.reason === 'tasks-change') {
        // Reject reads started before this hint, including during the consolidation window.
        invalidatePendingRequest()
        columnRefreshVersion.current += 1
        statusRefreshVersion.current += 1
        // Keep recovery callers waiting until the scheduled workspace read supersedes this entry.
        replaceColumnRefresh({
          routeKey: workspaceRouteKey,
          columns: new Promise<BoardColumnWithTasks[]>(() => { /* Superseded when the next read starts. */ }),
        })
        if (taskRealtimeRefreshTimeout.current === null) {
          // A fixed window bounds latency even under a continuous stream of mutations.
          taskRealtimeRefreshTimeout.current = window.setTimeout(() => {
            taskRealtimeRefreshTimeout.current = null
            if (activeWorkspaceRouteKey.current !== workspaceRouteKey) return
            setTaskRefreshRevision(revision => revision + 1)
            void reload({ preserveData: true })
          }, TASK_REALTIME_REFRESH_WINDOW_MS)
        }
        return
      }
      setTaskRefreshRevision(revision => revision + 1)
    }
    void reload({ preserveData: event.reason !== 'subscription-unavailable' })
  })
  useEffect(() => {
    if (draggingTaskId || draggingColumnId || movingTaskId || reorderingColumnId) return
    if (pendingRealtimeRefreshRoute.current !== workspaceRouteKey) return
    pendingRealtimeRefreshRoute.current = null
    setTaskRefreshRevision(revision => revision + 1)
    void reload({ preserveData: true })
  }, [draggingTaskId, draggingColumnId, movingTaskId, reorderingColumnId, reload, workspaceRouteKey])

  function deferPendingWorkspaceRefreshForDrag() {
    if (taskRealtimeRefreshTimeout.current !== null) {
      window.clearTimeout(taskRealtimeRefreshTimeout.current)
      taskRealtimeRefreshTimeout.current = null
      pendingRealtimeRefreshRoute.current = workspaceRouteKey
    }
    if (!isLoading || !workspace) return
    // A response started before the drag must not replace its source card or lane.
    pendingRealtimeRefreshRoute.current = workspaceRouteKey
    invalidatePendingRequest()
    columnRefreshVersion.current += 1
    statusRefreshVersion.current += 1
    replaceColumnRefresh(null)
  }
  const statuses = workspace?.statuses ?? []
  const columns = sortByOrder(workspaceColumns.routeKey === workspaceRouteKey ? workspaceColumns.columns : [])
  const canManageColumns = canManageBoardResources(board)
  const canManageStatuses = canManageColumns
  const canCreateTasks = canCreateBoardTasks(board)
  const taskActionsUnavailableMessage = getTaskActionsUnavailableMessage(board)

  const clearAddedColumnTimeout = useCallback(() => {
    if (addedColumnTimeoutRef.current !== null) {
      window.clearTimeout(addedColumnTimeoutRef.current)
      addedColumnTimeoutRef.current = null
    }
  }, [])

  useEffect(() => {
    return clearAddedColumnTimeout
  }, [clearAddedColumnTimeout])

  useEffect(() => {
    if (!isColumnRefreshRequired) {
      return undefined
    }

    const closeStaleFormsTimeout = window.setTimeout(() => {
      setColumnFormMode(null)
      setEditingColumn(null)
      setTaskFormColumnId(null)
    }, 0)

    return () => window.clearTimeout(closeStaleFormsTimeout)
  }, [isColumnRefreshRequired])

  const showAddedColumnTransition = useCallback((columnId: string | null) => {
    clearAddedColumnTimeout()
    setAddedColumnId(columnId)

    if (!columnId) {
      return
    }

    addedColumnTimeoutRef.current = window.setTimeout(() => {
      setAddedColumnId(currentColumnId => currentColumnId === columnId ? null : currentColumnId)
      addedColumnTimeoutRef.current = null
    }, COLUMN_LANE_ANIMATION_MS)
  }, [clearAddedColumnTimeout])

  const reloadWorkspaceSummary = useCallback(async () => {
    if (activeWorkspaceRouteKey.current !== workspaceRouteKey) return false
    // A summary cannot restore columns and statuses after the workspace was cleared.
    if (workspaceNeedsReload.current) return reload({ preserveData: true })
    const refreshVersion = columnRefreshVersion.current
    if (!projectId || !boardId) {
      workspaceNeedsReload.current = true
      setWorkspace(null)
      setWorkspaceColumns({
        routeKey: workspaceRouteKey,
        columns: [],
      })
      setWorkspaceError('Board route parameters are missing.')
      return false
    }

    try {
      const nextBoard = await getBoardWorkspaceSummary(projectId, boardId)
      if (
        activeWorkspaceRouteKey.current !== workspaceRouteKey
        || refreshVersion !== columnRefreshVersion.current
      ) return false
      // Accepted recovery metadata supersedes any older workspace or column read.
      invalidatePendingRequest()
      columnRefreshVersion.current += 1
      replaceColumnRefresh(null)
      setWorkspace(currentWorkspace => ({
        board: nextBoard,
        columns: currentWorkspace?.columns ?? [],
        statuses: currentWorkspace?.statuses ?? [],
      }))
      setWorkspaceError('')
      workspaceNeedsReload.current = false
      return true
    } catch (refreshError) {
      if (
        activeWorkspaceRouteKey.current !== workspaceRouteKey
        || refreshVersion !== columnRefreshVersion.current
      ) return false
      invalidatePendingRequest()
      columnRefreshVersion.current += 1
      replaceColumnRefresh(null)
      workspaceNeedsReload.current = true
      setWorkspace(null)
      setWorkspaceColumns({
        routeKey: workspaceRouteKey,
        columns: [],
      })
      setWorkspaceError(toReadableBoardWorkspaceError(refreshError))
      return false
    }
  }, [boardId, invalidatePendingRequest, projectId, reload, replaceColumnRefresh, setWorkspace, setWorkspaceError, workspaceRouteKey])

  const reloadColumns = useCallback(async (preserveScrollLeft?: number) => {
    if (!boardId || activeWorkspaceRouteKey.current !== workspaceRouteKey) {
      return false
    }

    // A column-only response cannot restore missing metadata or reconcile an outage.
    if (workspaceNeedsReload.current) {
      if (pendingRealtimeRefreshRoute.current === workspaceRouteKey) {
        pendingRealtimeRefreshRoute.current = null
        setTaskRefreshRevision(revision => revision + 1)
      }
      void reload({ preserveData: true })
      return waitForLatestColumns()
    }

    const refreshVersion = ++columnRefreshVersion.current
    // Local refreshes supersede pending workspace results, errors, and loading state.
    invalidatePendingRequest()
    const columnsRequest = getBoardColumnsWithTasks(boardId)
    replaceColumnRefresh({ routeKey: workspaceRouteKey, columns: columnsRequest })
    const nextColumns = await waitForLatestColumns()
    if (nextColumns === false || refreshVersion !== columnRefreshVersion.current) return nextColumns
    setWorkspaceColumns({
      routeKey: workspaceRouteKey,
      columns: nextColumns,
    })
    setRemovingDeletedColumnId(null)

    if (preserveScrollLeft !== undefined) {
      window.requestAnimationFrame(() => {
        if (columnBoardRef.current) {
          columnBoardRef.current.scrollLeft = preserveScrollLeft
        }
      })
    }

    return nextColumns
  }, [boardId, invalidatePendingRequest, reload, replaceColumnRefresh, waitForLatestColumns, workspaceRouteKey])

  const reloadStatuses = useCallback(async () => {
    if (!boardId || activeWorkspaceRouteKey.current !== workspaceRouteKey) {
      return false
    }

    const refreshVersion = ++statusRefreshVersion.current
    let nextStatuses: BoardStatus[]
    try {
      nextStatuses = await getBoardStatuses(boardId)
    } catch (refreshError) {
      if (refreshVersion !== statusRefreshVersion.current) return false
      throw refreshError
    }
    if (refreshVersion !== statusRefreshVersion.current) return false
    const previousStatuses = latestWorkspaceStatuses.current?.routeKey === workspaceRouteKey
      ? latestWorkspaceStatuses.current.statuses
      : []
    const previousOutcomes = new Map(previousStatuses.map(status => [status.id, (status.outcome ?? 'None')]))
    if (nextStatuses.some(status => previousOutcomes.has(status.id)
      && previousOutcomes.get(status.id) !== (status.outcome ?? 'None'))) {
      statusOutcomeRefreshRequired.current = true
    }
    latestWorkspaceStatuses.current = { routeKey: workspaceRouteKey, statuses: nextStatuses }
    setWorkspace(currentWorkspace => currentWorkspace
      ? {
          ...currentWorkspace,
          statuses: nextStatuses,
        }
      : currentWorkspace)
    // Conflict recovery can discover outcome changes made by another session.
    // Reconcile task cards, board state, and non-editing drawers together.
    if (statusOutcomeRefreshRequired.current) {
      if (await reloadColumns() === false) return false
      if (!await reloadWorkspaceSummary()) return false
      if (activeWorkspaceRouteKey.current !== workspaceRouteKey
        || refreshVersion !== statusRefreshVersion.current) return false
      setTaskRefreshRevision(revision => revision + 1)
      statusOutcomeRefreshRequired.current = false
    }
    return true
  }, [boardId, reloadColumns, reloadWorkspaceSummary, setWorkspace, workspaceRouteKey])

  const recoverFromColumnMutationError = useCallback(async (error: unknown, preserveScrollLeft?: number) => {
    const recovery = getColumnMutationRecovery(error)

    if (recovery === 'workspace') {
      return reloadWorkspaceSummary()
    }

    if (recovery === 'columns') {
      try {
        await reloadColumns(preserveScrollLeft)
        return true
      } catch {
        return reloadWorkspaceSummary()
      }
    }

    return true
  }, [reloadColumns, reloadWorkspaceSummary])

  const recoverFromStatusMutationError = useCallback(async (error: unknown) => {
    const recovery = getStatusMutationRecovery(error)

    if (recovery === 'workspace') {
      return reloadWorkspaceSummary()
    }

    if (recovery === 'statuses') {
      try {
        return await reloadStatuses()
      } catch {
        // Board metadata alone cannot reconcile cards after an outcome change.
        if (statusOutcomeRefreshRequired.current) return false
        return reloadWorkspaceSummary()
      }
    }

    return true
  }, [reloadStatuses, reloadWorkspaceSummary])

  const recoverFromTaskMutationError = useCallback(async (error: unknown) => {
    const recovery = getTaskMutationRecovery(error)

    if (recovery === 'workspace') {
      return reloadWorkspaceSummary()
    }

    if (recovery === 'columns') {
      try {
        if (await reloadColumns() === false) return false
        return reloadWorkspaceSummary()
      } catch {
        return reloadWorkspaceSummary()
      }
    }

    if (recovery === 'statuses') {
      try {
        await reloadStatuses()
        return true
      } catch {
        return reloadWorkspaceSummary()
      }
    }

    return true
  }, [reloadColumns, reloadStatuses, reloadWorkspaceSummary])

  function openCreateColumnModal() {
    if (isColumnRefreshRequired) {
      return
    }

    if (!canManageColumns) {
      setColumnActionError('Columns cannot be modified for this board.')
      return
    }

    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
    setEditingColumn(null)
    setColumnFormMode('create')
  }

  function openEditColumnModal(column: BoardColumnWithTasks) {
    if (!canManageColumns) {
      setColumnActionError('Columns cannot be modified for this board.')
      return
    }

    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
    setEditingColumn(column)
    setColumnFormMode('edit')
  }

  function closeColumnFormModal() {
    if (isSavingColumn) {
      return
    }

    setColumnFormMode(null)
    setEditingColumn(null)
  }

  async function handleColumnFormSubmit(name: string) {
    if (isColumnRefreshRequired) {
      return
    }

    if (!boardId || !canManageColumns || !columnFormMode) {
      setColumnActionError('Columns cannot be modified for this board.')
      return
    }

    setIsSavingColumn(true)
    showAddedColumnTransition(null)
    setRemovingDeletedColumnId(null)

    try {
      const successMessage = columnFormMode === 'create' ? 'Column created.' : 'Column updated.'
      let createdColumnId: string | null = null

      if (columnFormMode === 'create') {
        const createdColumn = await createBoardColumn(boardId, { name })
        createdColumnId = createdColumn.id
      } else if (editingColumn) {
        await updateBoardColumn(boardId, editingColumn.id, {
          name,
          version: editingColumn.version,
        })
      }

      try {
        await reloadColumns()
      } catch (refreshError) {
        const recovery = getColumnMutationRecovery(refreshError)
        if (recovery === 'workspace') {
          const didRecover = await recoverFromColumnMutationError(refreshError)
          setColumnActionMessage('')
          setColumnActionError(didRecover ? toReadableColumnMutationError(refreshError, 'Unable to refresh board state. Please try again.') : '')
          setIsColumnRefreshRequired(false)
          setColumnFormMode(null)
          setEditingColumn(null)
          return
        }

        setColumnActionMessage('')
        setColumnActionError(`${successMessage} Refresh columns to see the latest board state.`)
        setIsColumnRefreshRequired(true)
        setColumnFormMode(null)
        setEditingColumn(null)
        return
      }

      setColumnFormMode(null)
      setEditingColumn(null)
      setColumnActionError('')
      setIsColumnRefreshRequired(false)
      setColumnActionMessage(successMessage)
      showAddedColumnTransition(createdColumnId)
    } catch (error) {
      const errorMessage = toReadableColumnMutationError(error, `Unable to ${columnFormMode === 'create' ? 'create' : 'update'} column. Please try again.`)
      const didRecover = await recoverFromColumnMutationError(error)

      if (getColumnMutationRecovery(error) === 'workspace') {
        setColumnFormMode(null)
        setEditingColumn(null)
        setColumnActionError(didRecover ? errorMessage : '')
        return
      }

      throw error
    } finally {
      setIsSavingColumn(false)
    }
  }

  function openDeleteColumnConfirmation(column: BoardColumnWithTasks) {
    if (!canManageColumns) {
      setColumnActionError('Columns cannot be modified for this board.')
      return
    }

    if (column.isActive !== false) {
      setColumnActionMessage('')
      setColumnActionError('Deactivate the column before permanently deleting it.')
      return
    }

    if (column.tasks.length > 0) {
      setColumnActionMessage('')
      setColumnActionError('Column contains tasks.')
      setIsColumnRefreshRequired(false)
      return
    }

    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
    setDeleteColumnError('')
    setDeletingColumn(column)
  }

  async function handleColumnActiveState(column: BoardColumnWithTasks) {
    if (
      !boardId
      || !canManageColumns
      || isColumnRefreshRequired
      || columnLifecycleRequestPendingRef.current
    ) return

    const actionPastTense = column.isActive === false ? 'reactivated' : 'deactivated'
    columnLifecycleRequestPendingRef.current = true
    setIsUpdatingColumnLifecycle(true)

    try {
      try {
        await updateBoardColumnActiveState(boardId, column.id, column.isActive === false, column.version)
      } catch (error) {
        setColumnActionMessage('')
        const errorMessage = toReadableColumnMutationError(error, 'Unable to change column state. Please try again.')
        const recovery = getColumnMutationRecovery(error)

        if (recovery === 'workspace') {
          const didRecover = await reloadWorkspaceSummary()
          setColumnActionError(didRecover ? errorMessage : '')
          setIsColumnRefreshRequired(false)
          return
        }

        if (recovery === 'columns') {
          try {
            await reloadColumns()
            setColumnActionError(errorMessage)
            setIsColumnRefreshRequired(false)
          } catch {
            setColumnActionError(`${errorMessage} Refresh columns before trying again.`)
            setIsColumnRefreshRequired(true)
          }
          return
        }

        setColumnActionError(errorMessage)
        return
      }

      try {
        await reloadColumns()
        setColumnActionError('')
        setColumnActionMessage(`Column ${actionPastTense}.`)
        setIsColumnRefreshRequired(false)
      } catch {
        setColumnActionMessage('')
        setColumnActionError(`Column ${actionPastTense}. Refresh columns to see the latest board state.`)
        setIsColumnRefreshRequired(true)
      }
    } finally {
      columnLifecycleRequestPendingRef.current = false
      setIsUpdatingColumnLifecycle(false)
    }
  }

  async function handleDeleteColumnConfirm() {
    if (!boardId || !deletingColumn || !canManageColumns || isDeletingColumn) {
      return
    }

    const deletingColumnId = deletingColumn.id
    const deletingColumnVersion = deletingColumn.version

    setIsDeletingColumn(true)
    setColumnActionError('')
    setColumnActionMessage('')
    setDeleteColumnError('')
    showAddedColumnTransition(null)
    let didDeleteColumn = false

    try {
      await deleteBoardColumn(boardId, deletingColumnId, deletingColumnVersion)
      didDeleteColumn = true
      setDeletingColumn(null)
      setDeleteColumnError('')
      setRemovingDeletedColumnId(deletingColumnId)
      await waitForColumnLaneAnimation()
      await reloadColumns()
      setColumnActionError('')
      setColumnActionMessage('Column deleted.')
      setIsColumnRefreshRequired(false)
    } catch (error) {
      const errorMessage = toReadableColumnMutationError(error, 'Unable to delete column. Please try again.')
      const recovery = getColumnMutationRecovery(error)
      const didRecover = await recoverFromColumnMutationError(error)

      if (recovery === 'workspace') {
        setDeletingColumn(null)
        setDeleteColumnError('')
        setRemovingDeletedColumnId(null)
        setColumnActionError(didRecover ? errorMessage : '')
        return
      }

      if (didDeleteColumn) {
        setDeletingColumn(null)
        setDeleteColumnError('')
        setRemovingDeletedColumnId(null)
        setColumnActionError('Column deleted. Refresh columns to see the latest board state.')
        setIsColumnRefreshRequired(true)
        return
      }

      if (
        recovery === 'columns'
        && error instanceof ApiError
        && error.message.trim().replace(/\.$/, '').toLowerCase() === 'column must be inactive before it can be permanently deleted'
        && didRecover
      ) {
        setDeletingColumn(null)
        setDeleteColumnError('')
        setColumnActionError(errorMessage)
        setIsColumnRefreshRequired(false)
        return
      }

      setDeleteColumnError(errorMessage)
    } finally {
      setIsDeletingColumn(false)
    }
  }

  async function handleRefreshColumnsRequest() {
    if (isRefreshingColumns) {
      return false
    }

    setIsRefreshingColumns(true)

    try {
      if (await reloadColumns() === false) return false
      if (!await reloadWorkspaceSummary()) return false
      setColumnActionError('')
      setIsColumnRefreshRequired(false)
      return true
    } catch (refreshError) {
      const recovery = getColumnMutationRecovery(refreshError)
      if (recovery === 'workspace') {
        const didRecover = await recoverFromColumnMutationError(refreshError)
        setColumnActionError(didRecover
          ? toReadableColumnMutationError(refreshError, 'Unable to refresh board state. Please try again.')
          : 'Unable to refresh board state. Please try again.')
        setIsColumnRefreshRequired(false)
        return false
      }

      setColumnActionError('Unable to refresh columns. Please try again.')
      setIsColumnRefreshRequired(true)
      return false
    } finally {
      setIsRefreshingColumns(false)
    }
  }

  function closeDeleteColumnConfirmation() {
    if (isDeletingColumn) {
      return
    }

    setDeletingColumn(null)
    setDeleteColumnError('')
  }

  function openCreateTaskModal(columnId?: string) {
    if (isColumnRefreshRequired) {
      return
    }

    if (!canCreateTasks) {
      setColumnActionError('Tasks cannot be modified for this board.')
      return
    }

    const nextColumnId = columnId ?? columns[0]?.id ?? ''
    if (!nextColumnId) {
      setColumnActionMessage('')
      setColumnActionError('Create a column before adding tasks.')
      setIsColumnRefreshRequired(false)
      return
    }

    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
    setTaskFormColumnId(nextColumnId)
  }

  function openTaskDetails(taskId: string) {
    if (!isColumnRefreshRequired) {
      setColumnActionError('')
    }
    setColumnActionMessage('')
    setSelectedTaskId(taskId)
  }

  function closeTaskFormModal() {
    if (isSavingTask) {
      return
    }

    setTaskFormColumnId(null)
  }

  async function handleTaskFormSubmit(values: TaskFormValues, taskToEdit?: BoardTaskDetails) {
    if (isColumnRefreshRequired) {
      return
    }

    if (!boardId || !canCreateTasks) {
      setColumnActionError('Tasks cannot be modified for this board.')
      return
    }

    const selectedColumn = columns.find(column => column.id === values.columnId)
    let taskOrder = (selectedColumn?.tasks.length ?? 0) + 1

    setIsSavingTask(true)
    setColumnActionError('')
    setColumnActionMessage('')
    let didUpdateTaskDetails = false

    try {
      if (taskToEdit) {
        const dueDate = values.dueDate === taskToEdit.dueDate.slice(0, 10)
          ? taskToEdit.dueDate
          : toUtcIsoDate(values.dueDate)

        const nextAssigneeUserId = values.assigneeUserId.trim() || null
        const nextDescription = values.description.trim() || null
        const nextTitle = values.title.trim()
        const taskDetailsChanged = nextAssigneeUserId !== taskToEdit.assigneeUserId
          || nextDescription !== (taskToEdit.description?.trim() || null)
          || dueDate !== taskToEdit.dueDate
          || values.statusId !== taskToEdit.statusId
          || nextTitle !== taskToEdit.title.trim()

        if (taskDetailsChanged || values.columnId === taskToEdit.columnId) {
          await updateBoardTask(boardId, taskToEdit.id, {
            assigneeUserId: nextAssigneeUserId,
            description: nextDescription,
            dueDate,
            statusId: values.statusId,
            title: nextTitle,
            version: taskToEdit.version,
          })
          didUpdateTaskDetails = taskDetailsChanged
        }

        if (values.columnId !== taskToEdit.columnId) {
          let moveVersion = taskToEdit.version

          if (taskDetailsChanged) {
            const updatedTask = await getBoardTask(boardId, taskToEdit.id)
            const updateStillCurrent = updatedTask.title.trim() === nextTitle
              && (updatedTask.description?.trim() || null) === nextDescription
              && updatedTask.assigneeUserId === nextAssigneeUserId
              && updatedTask.statusId === values.statusId
              && dueDate !== null
              && Date.parse(updatedTask.dueDate) === Date.parse(dueDate)
              && updatedTask.columnId === taskToEdit.columnId
              && updatedTask.order === taskToEdit.order

            if (!updateStillCurrent) {
              try {
                await reloadColumns()
                await reloadWorkspaceSummary()
                setColumnActionError('')
                setIsColumnRefreshRequired(false)
              } catch {
                setColumnActionError('Unable to refresh columns. Please try again.')
                setIsColumnRefreshRequired(true)
              }

              throw new StaleTaskUpdateError(
                'Task was modified by another user after its details were saved. Review updates before continuing.',
              )
            }

            moveVersion = updatedTask.version
          }

          const targetColumnTasks = await getBoardTasks(boardId, values.columnId)
          taskOrder = targetColumnTasks.reduce(
            (highestOrder, task) => Math.max(highestOrder, task.order),
            0,
          ) + 1

          await moveBoardTask(boardId, taskToEdit.id, {
            order: taskOrder,
            targetColumnId: values.columnId,
            version: moveVersion,
          })
        }
      } else {
        await createBoardTask(boardId, {
          assigneeUserId: values.assigneeUserId.trim() || null,
          columnId: values.columnId,
          description: values.description.trim() || null,
          dueDate: toUtcIsoDate(values.dueDate),
          order: taskOrder,
          statusId: values.statusId,
          title: values.title.trim(),
        })
      }

      try {
        await reloadColumns()
        await reloadWorkspaceSummary()
      } catch (refreshError) {
        const recovery = getTaskMutationRecovery(refreshError)
        if (recovery === 'workspace') {
          const didRecover = await recoverFromTaskMutationError(refreshError)
          setTaskFormColumnId(null)
          const refreshErrorMessage = toReadableTaskMutationError(refreshError, 'Unable to refresh board state. Please try again.')
          setColumnActionError(didRecover ? refreshErrorMessage : '')
          setIsColumnRefreshRequired(false)

          if (taskToEdit) {
            throw new TaskWorkspaceRecoveryError(`Task updated, but the board state could not be refreshed. ${refreshErrorMessage}`)
          }

          return
        }

        setTaskFormColumnId(null)
        const refreshFailureMessage = `Task ${taskToEdit ? 'updated' : 'created'}. Refresh columns to see the latest board state.`
        setColumnActionError(refreshFailureMessage)
        setIsColumnRefreshRequired(true)

        if (taskToEdit) {
          throw new PartialTaskUpdateError(refreshFailureMessage)
        }

        return
      }

      setTaskFormColumnId(null)
      setColumnActionError('')
      setIsColumnRefreshRequired(false)
      setColumnActionMessage(`Task ${taskToEdit ? 'updated' : 'created'}.`)
    } catch (error) {
      if (
        error instanceof PartialTaskUpdateError
        || error instanceof StaleTaskUpdateError
        || error instanceof TaskWorkspaceRecoveryError
      ) {
        throw error
      }

      const errorMessage = toReadableTaskMutationError(error, `Unable to ${taskToEdit ? 'update' : 'create'} task. Please try again.`)

      if (taskToEdit && isMissingTaskError(error)) {
        try {
          await reloadColumns()
          await reloadWorkspaceSummary()
          setColumnActionError(errorMessage)
          setIsColumnRefreshRequired(false)
        } catch {
          const didRecover = await reloadWorkspaceSummary()
          setColumnActionError(didRecover ? `${errorMessage} Refresh columns to see the latest board state.` : '')
          setIsColumnRefreshRequired(didRecover)
        }
        throw new MissingTaskUpdateError(errorMessage)
      }

      if (taskToEdit && didUpdateTaskDetails) {
        const recovery = getTaskMutationRecovery(error)

        if (recovery === 'workspace') {
          const didRecover = await recoverFromTaskMutationError(error)
          setTaskFormColumnId(null)
          setColumnActionError(didRecover ? errorMessage : '')
          setIsColumnRefreshRequired(false)
          throw new PartialTaskUpdateError(
            `Task details were saved, but the column could not be changed. ${errorMessage}`,
          )
        }

        try {
          await reloadColumns()
          await reloadWorkspaceSummary()
          setColumnActionError('')
          setIsColumnRefreshRequired(false)
        } catch {
          setColumnActionError('Task details were saved, but the board could not be refreshed. Refresh columns to see the latest state.')
          setIsColumnRefreshRequired(true)
        }

        throw new PartialTaskUpdateError(
          `Task details were saved, but the column could not be changed. ${errorMessage} Review updates before trying the column change again.`,
        )
      }

      if (taskToEdit && isTaskConcurrencyError(error)) {
        try {
          await reloadColumns()
          await reloadWorkspaceSummary()
          setColumnActionError('')
          setIsColumnRefreshRequired(false)
        } catch {
          setColumnActionError('Unable to refresh columns. Please try again.')
          setIsColumnRefreshRequired(true)
        }
        throw new StaleTaskUpdateError(errorMessage)
      }
      const recovery = getTaskMutationRecovery(error)
      const didRecover = await recoverFromTaskMutationError(error)

      if (recovery === 'workspace') {
        setTaskFormColumnId(null)
        setColumnActionError(didRecover ? errorMessage : '')
        setIsColumnRefreshRequired(false)

        if (taskToEdit) {
          throw new TaskWorkspaceRecoveryError(errorMessage)
        }

        return
      }

      if (recovery === 'columns' || recovery === 'statuses') {
        setColumnActionError(didRecover ? errorMessage : '')

        if (taskToEdit) {
          throw new InactiveTaskFormStateError(errorMessage)
        }
      }

      throw error
    } finally {
      setIsSavingTask(false)
    }
  }

  function openStatusManagementModal() {
    setStatusActionMessage('')
    setDeleteStatusError('')
    setEditingStatus(null)
    setAddedStatusId(null)
    setDeletingStatus(null)
    setClosingDeletedStatusId(null)
    setRemovingDeletedStatusId(null)
    setIsStatusManagementOpen(true)
  }

  function closeStatusManagementModal() {
    if (isSavingStatus || isDeletingStatus || isRefreshingStatuses || isUpdatingStatusLifecycle || isStatusRefreshRequired) {
      return
    }

    setIsStatusManagementOpen(false)
    setEditingStatus(null)
    setAddedStatusId(null)
    setDeletingStatus(null)
    setClosingDeletedStatusId(null)
    setRemovingDeletedStatusId(null)
    setDeleteStatusError('')
  }

  function startEditStatus(status: BoardStatus) {
    if (!canManageStatuses) {
      setStatusActionMessage('')
      setStatusActionError('Statuses cannot be modified for this board.')
      return
    }

    setEditingStatus(status)
    setAddedStatusId(null)
    setDeletingStatus(null)
    setClosingDeletedStatusId(null)
    setRemovingDeletedStatusId(null)
    setDeleteStatusError('')
    setStatusActionError('')
    setStatusActionMessage('')
  }

  function openDeleteStatusConfirmation(status: BoardStatus) {
    if (!canManageStatuses) {
      setStatusActionMessage('')
      setStatusActionError('Statuses cannot be modified for this board.')
      return
    }

    if (status.isActive !== false) {
      setStatusActionMessage('')
      setStatusActionError('Deactivate the status before permanently deleting it.')
      return
    }

    setDeletingStatus(status)
    setAddedStatusId(null)
    setClosingDeletedStatusId(null)
    setRemovingDeletedStatusId(null)
    setDeleteStatusError('')
    setStatusActionError('')
    setStatusActionMessage('')
  }

  function closeDeleteStatusConfirmation() {
    if (isDeletingStatus) {
      return
    }

    setDeletingStatus(null)
    setAddedStatusId(null)
    setClosingDeletedStatusId(null)
    setRemovingDeletedStatusId(null)
    setDeleteStatusError('')
  }

  async function handleStatusReorder(status: BoardStatus, order: number) {
    if (!boardId || !canManageStatuses || isSavingStatus || isDeletingStatus || isUpdatingStatusLifecycle || isStatusRefreshRequired) return
    const routeKey = workspaceRouteKey
    setIsSavingStatus(true)
    setStatusActionError('')
    setStatusActionMessage('')
    let didReorder = false
    try {
      await reorderBoardStatus(boardId, status.id, { order, version: status.version })
      didReorder = true
      await reloadStatuses()
      if (activeWorkspaceRouteKey.current !== routeKey) return
      setStatusActionMessage('Status reordered.')
      setIsStatusRefreshRequired(false)
    } catch (error) {
      if (activeWorkspaceRouteKey.current !== routeKey) return
      const recovery = getStatusMutationRecovery(error)
      const didRecover = await recoverFromStatusMutationError(error)
      if (activeWorkspaceRouteKey.current !== routeKey) return
      if (recovery === 'workspace') {
        setIsStatusManagementOpen(false)
        setColumnActionError(didRecover ? toReadableStatusMutationError(error, 'Unable to reorder status.') : '')
      } else if (didReorder) {
        setStatusActionError('Status reordered. Refresh statuses to see the latest order.')
        setIsStatusRefreshRequired(true)
      } else {
        setStatusActionError(toReadableStatusMutationError(error, 'Unable to reorder status. Please try again.'))
        setIsStatusRefreshRequired(recovery === 'statuses' && !didRecover)
      }
    } finally {
      setIsSavingStatus(false)
    }
  }

  async function handleStatusFormSubmit(name: string, outcome: StatusOutcome) {
    if (!boardId || !canManageStatuses) {
      setStatusActionError('Statuses cannot be modified for this board.')
      return
    }

    setIsSavingStatus(true)
    setStatusActionError('')
    setStatusActionMessage('')
    setAddedStatusId(null)

    try {
      const successMessage = editingStatus ? 'Status updated.' : 'Status created.'
      let createdStatusId: string | null = null

      if (editingStatus) {
        await updateBoardStatus(boardId, editingStatus.id, {
          name,
          version: editingStatus.version,
          outcome,
        })
      } else {
        const createdStatus = await createBoardStatus(boardId, { name, outcome })
        createdStatusId = createdStatus.id
      }

      try {
        if (editingStatus && (editingStatus.outcome ?? 'None') !== outcome) {
          statusOutcomeRefreshRequired.current = true
        }
        await reloadStatuses()
      } catch (refreshError) {
        const recovery = getStatusMutationRecovery(refreshError)

        if (recovery === 'workspace') {
          const didRecover = await recoverFromStatusMutationError(refreshError)
          setIsStatusManagementOpen(false)
          setEditingStatus(null)
          setDeletingStatus(null)
          setDeleteStatusError('')
          setStatusActionError('')
          setStatusActionMessage('')
          setColumnActionError(didRecover ? toReadableStatusMutationError(refreshError, 'Unable to refresh board state. Please try again.') : '')
          setIsStatusRefreshRequired(false)
          return
        }

        setEditingStatus(null)
        setDeletingStatus(null)
        setDeleteStatusError('')
        setStatusActionMessage('')
        setStatusActionError(`${successMessage} Refresh statuses to see the latest board state.`)
        setIsStatusRefreshRequired(true)
        return
      }

      setEditingStatus(null)
      setDeletingStatus(null)
      setDeleteStatusError('')
      setStatusActionError('')
      setStatusActionMessage(successMessage)
      setIsStatusRefreshRequired(false)
      setAddedStatusId(createdStatusId)
      if (createdStatusId) {
        window.setTimeout(() => {
          setAddedStatusId(currentStatusId => currentStatusId === createdStatusId ? null : currentStatusId)
        }, STATUS_ROW_ANIMATION_MS)
      }
    } catch (error) {
      const errorMessage = toReadableStatusMutationError(error, `Unable to ${editingStatus ? 'update' : 'create'} status. Please try again.`)
      const recovery = getStatusMutationRecovery(error)
      const didRecover = await recoverFromStatusMutationError(error)

      if (recovery === 'workspace') {
        setIsStatusManagementOpen(false)
        setEditingStatus(null)
        setDeletingStatus(null)
        setStatusActionError('')
        setStatusActionMessage('')
        setColumnActionError(didRecover ? errorMessage : '')
        setIsStatusRefreshRequired(false)
        return
      }

      if (recovery === 'statuses') {
        const outcomeRefreshFailed = !didRecover && statusOutcomeRefreshRequired.current
        setStatusActionError(outcomeRefreshFailed
          ? `${errorMessage} Refresh statuses to see the latest task outcomes.`
          : didRecover ? errorMessage : '')
        setIsStatusRefreshRequired(outcomeRefreshFailed)
        throw error
      }

      throw error
    } finally {
      setIsSavingStatus(false)
    }
  }

  async function handleDeleteStatusConfirm() {
    if (!boardId || !deletingStatus || !canManageStatuses || isDeletingStatus) {
      return
    }

    setIsDeletingStatus(true)
    setStatusActionError('')
    setStatusActionMessage('')
    setDeleteStatusError('')
    let didDeleteStatus = false

    try {
      await deleteBoardStatus(boardId, deletingStatus.id, deletingStatus.version)
      didDeleteStatus = true
      setClosingDeletedStatusId(deletingStatus.id)
      await waitForStatusDeleteAnimation()
      setDeletingStatus(null)
      setClosingDeletedStatusId(null)
      setRemovingDeletedStatusId(deletingStatus.id)
      await waitForStatusDeleteAnimation()
      await reloadStatuses()
      setRemovingDeletedStatusId(null)
      setEditingStatus(currentStatus => currentStatus?.id === deletingStatus.id ? null : currentStatus)
      setDeleteStatusError('')
      setStatusActionError('')
      setStatusActionMessage('Status deleted.')
      setIsStatusRefreshRequired(false)
    } catch (error) {
      const errorMessage = toReadableStatusMutationError(error, 'Unable to delete status. Please try again.')
      const recovery = getStatusMutationRecovery(error)
      const didRecover = await recoverFromStatusMutationError(error)

      if (recovery === 'workspace') {
        setIsStatusManagementOpen(false)
        setDeletingStatus(null)
        setClosingDeletedStatusId(null)
        setRemovingDeletedStatusId(null)
        setDeleteStatusError('')
        setColumnActionError(didRecover ? errorMessage : '')
        setIsStatusRefreshRequired(false)
        return
      }

      if (didDeleteStatus) {
        setDeletingStatus(null)
        setClosingDeletedStatusId(null)
        setRemovingDeletedStatusId(null)
        setDeleteStatusError('')
        setStatusActionError('Status deleted. Refresh statuses to see the latest board state.')
        setIsStatusRefreshRequired(true)
        return
      }

      if (
        recovery === 'statuses'
        && error instanceof ApiError
        && error.message.trim().replace(/\.$/, '').toLowerCase() === 'status must be inactive before it can be permanently deleted'
        && didRecover
      ) {
        setDeletingStatus(null)
        setDeleteStatusError('')
        setStatusActionError(errorMessage)
        setIsStatusRefreshRequired(false)
        return
      }

      setDeleteStatusError(didRecover ? errorMessage : '')
      if (didRecover) {
        setIsStatusRefreshRequired(false)
      }
    } finally {
      setIsDeletingStatus(false)
    }
  }

  async function handleTaskActiveState(task: BoardTaskDetails) {
    if (!boardId || !canCreateTasks || isColumnRefreshRequired) return false
    try {
      await updateBoardTaskActiveState(boardId, task.id, task.isActive === false, task.version)
    } catch (error) {
      if (getTaskMutationRecovery(error) === 'workspace') {
        await reloadWorkspaceSummary()
        setIsColumnRefreshRequired(false)
      } else if (isTaskConcurrencyError(error) || getTaskMutationRecovery(error) === 'columns') {
        try {
          await reloadColumns()
          await reloadWorkspaceSummary()
          setIsColumnRefreshRequired(false)
        } catch {
          setColumnActionMessage('')
          setColumnActionError('Unable to refresh columns after the task state conflict. Refresh columns before trying again.')
          setIsColumnRefreshRequired(true)
        }
      } else if (getTaskMutationRecovery(error) === 'statuses') {
        try {
          await reloadStatuses()
          setIsStatusRefreshRequired(false)
        } catch {
          setStatusActionMessage('')
          setStatusActionError('Unable to refresh statuses after the task state conflict. Refresh statuses before trying again.')
          setIsStatusRefreshRequired(true)
        }
      }

      throw error
    }
    const actionPastTense = task.isActive === false ? 'reactivated' : 'deactivated'

    try {
      await reloadColumns()
      await reloadWorkspaceSummary()
      setSelectedTaskId(task.id)
      setColumnActionError('')
      setColumnActionMessage(`Task ${actionPastTense}.`)
      setIsColumnRefreshRequired(false)
      return true
    } catch {
      setColumnActionMessage('')
      setColumnActionError(`Task ${actionPastTense}. Refresh columns to see the latest board state.`)
      setIsColumnRefreshRequired(true)
      return false
    }
  }

  async function handlePermanentTaskDelete(task: BoardTaskDetails) {
    if (!boardId || !canCreateTasks || task.isActive !== false) return false
    try {
      await deleteBoardTask(boardId, task.id, task.version)
    } catch (error) {
      if (isTaskDeleteConflict(error)) {
        try {
          await reloadColumns()
          await reloadWorkspaceSummary()
          setIsColumnRefreshRequired(false)
        } catch {
          setColumnActionMessage('')
          setColumnActionError('Unable to refresh columns after the task deletion conflict. Refresh columns before trying again.')
          setIsColumnRefreshRequired(true)
        }
      }

      throw error
    }

    try {
      await reloadColumns()
      await reloadWorkspaceSummary()
      setSelectedTaskId(null)
      setColumnActionError('')
      setColumnActionMessage('Task permanently deleted.')
      setIsColumnRefreshRequired(false)
      return true
    } catch {
      setColumnActionMessage('')
      setColumnActionError('Task permanently deleted. Refresh columns to see the latest board state.')
      setIsColumnRefreshRequired(true)
      return false
    }
  }

  async function handleStatusActiveState(status: BoardStatus) {
    if (
      !boardId
      || !canManageStatuses
      || isStatusRefreshRequired
      || editingStatus
      || deletingStatus
      || statusLifecycleRequestPendingRef.current
    ) return

    const actionPastTense = status.isActive === false ? 'reactivated' : 'deactivated'
    statusLifecycleRequestPendingRef.current = true
    setIsUpdatingStatusLifecycle(true)

    try {
      try {
        await updateBoardStatusActiveState(boardId, status.id, status.isActive === false, status.version)
      } catch (error) {
        setStatusActionMessage('')
        const errorMessage = toReadableStatusMutationError(error, 'Unable to change status state. Please try again.')
        const recovery = getStatusMutationRecovery(error)

        if (recovery === 'workspace') {
          const didRecover = await reloadWorkspaceSummary()
          setStatusActionError(didRecover ? errorMessage : '')
          setIsStatusRefreshRequired(false)
          return
        }

        if (recovery === 'statuses') {
          try {
            await reloadStatuses()
            setStatusActionError(errorMessage)
            setIsStatusRefreshRequired(false)
          } catch {
            setStatusActionError(`${errorMessage} Refresh statuses before trying again.`)
            setIsStatusRefreshRequired(true)
          }
          return
        }

        setStatusActionError(errorMessage)
        return
      }

      try {
        await reloadStatuses()
        setStatusActionError('')
        setStatusActionMessage(`Status ${actionPastTense}.`)
        setIsStatusRefreshRequired(false)
      } catch {
        setStatusActionMessage('')
        setStatusActionError(`Status ${actionPastTense}. Refresh statuses to see the latest board state.`)
        setIsStatusRefreshRequired(true)
      }
    } finally {
      statusLifecycleRequestPendingRef.current = false
      setIsUpdatingStatusLifecycle(false)
    }
  }

  async function handleRefreshStatusesRequest() {
    if (isRefreshingStatuses) {
      return
    }

    setIsRefreshingStatuses(true)

    try {
      await reloadStatuses()
      setStatusActionError('')
      setIsStatusRefreshRequired(false)
    } catch (refreshError) {
      const recovery = getStatusMutationRecovery(refreshError)
      if (recovery === 'workspace') {
        const didRecover = await recoverFromStatusMutationError(refreshError)
        setIsStatusManagementOpen(false)
        setStatusActionError('')
        setColumnActionError(didRecover ? toReadableStatusMutationError(refreshError, 'Unable to refresh board state. Please try again.') : '')
        setIsStatusRefreshRequired(false)
        return
      }

      setStatusActionError('Unable to refresh statuses. Please try again.')
    } finally {
      setIsRefreshingStatuses(false)
    }
  }

  function handleTaskDragStart(event: DragEvent<HTMLElement>, task: BoardTask) {
    event.stopPropagation()
    if (!canCreateTasks || isColumnRefreshRequired || movingTaskId || task.isActive === false) {
      event.preventDefault()
      return
    }

    if (!Number.isInteger(task.version) || task.version <= 0) {
      event.preventDefault()
      setColumnActionMessage('')
      setColumnActionError('Task movement data is outdated. Refreshing columns; try moving the task again.')
      setIsColumnRefreshRequired(true)
      void reloadColumns()
        .then((nextColumns) => {
          const hasMovementVersions = nextColumns !== false
            && nextColumns.every(column => column.tasks.every(
              nextTask => Number.isInteger(nextTask.version) && nextTask.version > 0,
            ))
          if (!hasMovementVersions) {
            setColumnActionError('Task movement data is unavailable. Restart the API and refresh columns before trying again.')
            setIsColumnRefreshRequired(true)
            return
          }

          setColumnActionError('')
          setColumnActionMessage('Task movement data refreshed. Try moving the task again.')
          setIsColumnRefreshRequired(false)
        })
        .catch(() => {
          setColumnActionError('Task movement data is unavailable. Restart the API and refresh columns before trying again.')
          setIsColumnRefreshRequired(true)
        })
      return
    }

    stopColumnEdgeScroll()
    event.dataTransfer.effectAllowed = 'move'
    event.dataTransfer.setData('application/x-kanbancore-task', task.id)
    deferPendingWorkspaceRefreshForDrag()
    draggingTaskRef.current = task
    setDraggingTaskId(task.id)
    setTaskDropColumnId(null)
    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
  }

  function handleTaskDragEnd() {
    stopColumnEdgeScroll()
    draggingTaskRef.current = null
    setDraggingTaskId(null)
    setTaskDropColumnId(null)
  }

  function handleTaskDragOver(event: DragEvent<HTMLElement>, targetColumn: BoardColumnWithTasks) {
    const draggedTask = draggingTaskRef.current
    if (!canCreateTasks || !draggedTask || movingTaskId) {
      return
    }

    event.preventDefault()
    event.stopPropagation()
    if (targetColumn.isActive === false) {
      event.dataTransfer.dropEffect = 'none'
      setTaskDropColumnId(null)
      setColumnActionMessage('')
      setColumnActionError(`Task cannot be moved to ${targetColumn.name} because the column is inactive.`)
      return
    }

    event.dataTransfer.dropEffect = 'move'
    updateColumnEdgeScroll(event.clientX)
    setTaskDropColumnId(draggedTask.columnId === targetColumn.id ? null : targetColumn.id)
  }

  async function handleTaskDrop(event: DragEvent<HTMLElement>, targetColumn: BoardColumnWithTasks) {
    const draggedTask = draggingTaskRef.current
    event.stopPropagation()

    if (!boardId || !canCreateTasks || isColumnRefreshRequired || !draggedTask || movingTaskId) {
      handleTaskDragEnd()
      return
    }

    event.preventDefault()
    if (targetColumn.isActive === false) {
      setColumnActionError(`Task cannot be moved to ${targetColumn.name} because the column is inactive.`)
      handleTaskDragEnd()
      return
    }
    if (draggedTask.columnId === targetColumn.id || !columns.some(column => column.id === targetColumn.id)) {
      handleTaskDragEnd()
      return
    }

    const preservedScrollLeft = columnBoardRef.current?.scrollLeft ?? 0
    let didMoveTask = false
    setMovingTaskId(draggedTask.id)
    setColumnActionError('')
    setColumnActionMessage('')

    try {
      const targetTasks = await getBoardTasks(boardId, targetColumn.id)
      const order = targetTasks.reduce((highestOrder, task) => Math.max(highestOrder, task.order), 0) + 1

      await moveBoardTask(boardId, draggedTask.id, {
        order,
        targetColumnId: targetColumn.id,
        version: draggedTask.version,
      })
      didMoveTask = true
      await reloadColumns(preservedScrollLeft)
      setColumnActionError('')
      setColumnActionMessage(`Task moved to ${targetColumn.name}.`)
      setIsColumnRefreshRequired(false)
    } catch (error) {
      setColumnActionMessage('')
      if (getTaskMutationRecovery(error) === 'workspace') {
        const didRecover = await recoverFromTaskMutationError(error)
        const errorMessage = toReadableTaskMutationError(error, 'Unable to refresh board state. Please try again.')
        setColumnActionError(didRecover && didMoveTask ? `Task moved, but the board state could not be refreshed. ${errorMessage}` : didRecover ? errorMessage : '')
        setIsColumnRefreshRequired(false)
      } else if (didMoveTask) {
        setColumnActionError(`Task moved to ${targetColumn.name}. Refresh columns to see the latest board state.`)
        setIsColumnRefreshRequired(true)
      } else {
        try {
          await reloadColumns(preservedScrollLeft)
          if (isTaskConcurrencyError(error) && pendingRealtimeRefreshRoute.current !== workspaceRouteKey) {
            await reloadWorkspaceSummary()
          }
          setColumnActionError(toReadableTaskMutationError(error, 'Unable to move task. Please try again.'))
          setIsColumnRefreshRequired(false)
        } catch {
          setColumnActionError('Unable to move task or refresh columns. Refresh columns before trying again.')
          setIsColumnRefreshRequired(true)
        }
      }
    } finally {
      setMovingTaskId(null)
      handleTaskDragEnd()
    }
  }

  function handleColumnDragStart(event: DragEvent<HTMLElement>, column: BoardColumnWithTasks) {
    if (!canManageColumns || isColumnRefreshRequired || reorderingColumnId) {
      event.preventDefault()
      return
    }

    stopColumnEdgeScroll()
    event.dataTransfer.effectAllowed = 'move'
    event.dataTransfer.setData('text/plain', column.id)
    deferPendingWorkspaceRefreshForDrag()
    draggingColumnIdRef.current = column.id
    setDraggingColumnId(column.id)
    setDragOverColumnId(null)
    setColumnActionError('')
    setColumnActionMessage('')
    setIsColumnRefreshRequired(false)
  }

  function handleColumnDragOver(event: DragEvent<HTMLElement>, column: BoardColumnWithTasks) {
    const activeDraggingColumnId = draggingColumnIdRef.current ?? draggingColumnId
    if (!canManageColumns || !activeDraggingColumnId || reorderingColumnId) {
      return
    }

    event.preventDefault()
    event.dataTransfer.dropEffect = 'move'
    updateColumnEdgeScroll(event.clientX)

    if (activeDraggingColumnId === column.id) {
      return
    }

    setDragOverColumnId(column.id)
  }

  function handleColumnDragEnd() {
    stopColumnEdgeScroll()
    draggingColumnIdRef.current = null
    setDraggingColumnId(null)
    setDragOverColumnId(null)
  }

  async function handleColumnDrop(event: DragEvent<HTMLElement>, targetColumn: BoardColumnWithTasks) {
    if (!boardId || !canManageColumns || isColumnRefreshRequired || reorderingColumnId) {
      handleColumnDragEnd()
      return
    }

    event.preventDefault()
    stopColumnEdgeScroll()

    const draggedColumnId = draggingColumnIdRef.current ?? draggingColumnId ?? event.dataTransfer.getData('text/plain')
    if (!draggedColumnId || draggedColumnId === targetColumn.id) {
      handleColumnDragEnd()
      return
    }

    const draggedColumn = columns.find(column => column.id === draggedColumnId)
    if (!draggedColumn) {
      handleColumnDragEnd()
      return
    }

    setReorderingColumnId(draggedColumn.id)
    setColumnActionError('')
    setColumnActionMessage('')
    const preservedScrollLeft = columnBoardRef.current?.scrollLeft ?? 0
    let didReorderColumn = false

    try {
      await reorderBoardColumn(boardId, draggedColumn.id, {
        order: targetColumn.order,
        version: draggedColumn.version,
      })
      didReorderColumn = true
      await reloadColumns(preservedScrollLeft)
      setColumnActionError('')
      setColumnActionMessage('Column order updated.')
      setIsColumnRefreshRequired(false)
    } catch (error) {
      setColumnActionMessage('')
      const recovery = getColumnMutationRecovery(error)
      const didRecover = await recoverFromColumnMutationError(error, preservedScrollLeft)
      if (recovery === 'workspace') {
        setColumnActionError(didRecover ? toReadableColumnMutationError(error, 'Unable to refresh board state. Please try again.') : '')
        setIsColumnRefreshRequired(false)
        return
      }

      if (didReorderColumn) {
        setColumnActionError('Column order updated. Refresh columns to see the latest board state.')
        setIsColumnRefreshRequired(true)
        return
      }

      setColumnActionError(didRecover ? toReadableColumnMutationError(error, 'Unable to reorder column. Please try again.') : '')
    } finally {
      setReorderingColumnId(null)
      handleColumnDragEnd()
    }
  }

  const stopColumnEdgeScroll = useCallback(() => {
    edgeScrollSpeedRef.current = 0
    edgeScrollDelayDirectionRef.current = null
    edgeScrollDirectionRef.current = null
    setColumnEdgeScrollDirection(null)

    if (edgeScrollDelayRef.current !== null) {
      window.clearTimeout(edgeScrollDelayRef.current)
      edgeScrollDelayRef.current = null
    }

    if (edgeScrollFrameRef.current !== null) {
      window.cancelAnimationFrame(edgeScrollFrameRef.current)
      edgeScrollFrameRef.current = null
    }
  }, [])

  const startColumnEdgeScroll = useCallback((nextSpeed: number, direction: 'left' | 'right') => {
    edgeScrollSpeedRef.current = nextSpeed
    edgeScrollDirectionRef.current = direction
    setColumnEdgeScrollDirection(direction)

    if (edgeScrollFrameRef.current !== null) {
      return
    }

    function scrollNextFrame() {
      const boardElement = columnBoardRef.current
      const speed = edgeScrollSpeedRef.current

      if (!boardElement || speed === 0) {
        edgeScrollFrameRef.current = null
        return
      }

      const maxScrollLeft = boardElement.scrollWidth - boardElement.clientWidth
      if ((speed < 0 && boardElement.scrollLeft <= 0) || (speed > 0 && boardElement.scrollLeft >= maxScrollLeft)) {
        stopColumnEdgeScroll()
        return
      }

      boardElement.scrollLeft += speed
      edgeScrollFrameRef.current = window.requestAnimationFrame(scrollNextFrame)
    }

    edgeScrollFrameRef.current = window.requestAnimationFrame(scrollNextFrame)
  }, [stopColumnEdgeScroll])

  function scheduleColumnEdgeScroll(nextSpeed: number, direction: 'left' | 'right') {
    if (edgeScrollDirectionRef.current === direction && edgeScrollFrameRef.current !== null) {
      edgeScrollSpeedRef.current = nextSpeed
      return
    }

    if (edgeScrollDelayRef.current !== null && edgeScrollDelayDirectionRef.current === direction) {
      edgeScrollSpeedRef.current = nextSpeed
      return
    }

    stopColumnEdgeScroll()
    edgeScrollSpeedRef.current = nextSpeed
    edgeScrollDelayDirectionRef.current = direction
    edgeScrollDelayRef.current = window.setTimeout(() => {
      edgeScrollDelayRef.current = null
      edgeScrollDelayDirectionRef.current = null
      startColumnEdgeScroll(edgeScrollSpeedRef.current, direction)
    }, COLUMN_EDGE_SCROLL_DELAY_MS)
  }

  function updateColumnEdgeScroll(clientX: number) {
    const boardElement = columnBoardRef.current
    if (!boardElement) {
      stopColumnEdgeScroll()
      return
    }

    if (boardElement.scrollWidth <= boardElement.clientWidth) {
      stopColumnEdgeScroll()
      return
    }

    const bounds = boardElement.getBoundingClientRect()
    const distanceFromLeft = clientX - bounds.left
    const distanceFromRight = bounds.right - clientX

    if (distanceFromLeft < COLUMN_EDGE_SCROLL_ZONE_PX && boardElement.scrollLeft > 0) {
      const intensity = 1 - Math.max(distanceFromLeft, 0) / COLUMN_EDGE_SCROLL_ZONE_PX
      scheduleColumnEdgeScroll(-Math.max(1, Math.ceil(intensity * COLUMN_EDGE_SCROLL_MAX_SPEED)), 'left')
      return
    }

    const maxScrollLeft = boardElement.scrollWidth - boardElement.clientWidth
    if (distanceFromRight < COLUMN_EDGE_SCROLL_ZONE_PX && boardElement.scrollLeft < maxScrollLeft) {
      const intensity = 1 - Math.max(distanceFromRight, 0) / COLUMN_EDGE_SCROLL_ZONE_PX
      scheduleColumnEdgeScroll(Math.max(1, Math.ceil(intensity * COLUMN_EDGE_SCROLL_MAX_SPEED)), 'right')
      return
    }

    stopColumnEdgeScroll()
  }

  function handleColumnBoardPointerMove(event: PointerEvent<HTMLElement>) {
    if (!(draggingColumnIdRef.current ?? draggingColumnId)) {
      stopColumnEdgeScroll()
      return
    }

    updateColumnEdgeScroll(event.clientX)
  }

  function handleColumnBoardDragOver(event: DragEvent<HTMLElement>) {
    if (!canManageColumns || !(draggingColumnIdRef.current ?? draggingColumnId) || reorderingColumnId) {
      return
    }

    event.preventDefault()
    event.dataTransfer.dropEffect = 'move'
    updateColumnEdgeScroll(event.clientX)
  }

  const attachColumnBoard = useCallback((boardElement: HTMLElement | null) => {
    columnBoardRef.current = boardElement
    if (!boardElement) {
      return undefined
    }
    const scrollContainer = boardElement

    function handleColumnBoardWheel(event: globalThis.WheelEvent) {
      const targetElement = event.target instanceof HTMLElement ? event.target : null

      if (!targetElement || scrollContainer.scrollWidth <= scrollContainer.clientWidth) {
        return
      }

      const scrollableTaskList = targetElement.closest('.board-task-list')
      if (
        scrollableTaskList instanceof HTMLElement
        && scrollContainer.contains(scrollableTaskList)
        && canConsumeVerticalWheel(scrollableTaskList, event.deltaY)
      ) {
        return
      }

      const horizontalDelta = event.deltaX || event.deltaY
      if (horizontalDelta === 0) {
        return
      }

      event.preventDefault()
      scrollContainer.scrollLeft += horizontalDelta
    }

    scrollContainer.addEventListener('wheel', handleColumnBoardWheel, { passive: false })

    return () => {
      scrollContainer.removeEventListener('wheel', handleColumnBoardWheel)
      columnBoardRef.current = null
    }
  }, [])

  useEffect(() => stopColumnEdgeScroll, [stopColumnEdgeScroll])

  return (
    <main className="board-workspace-page" aria-labelledby="board-workspace-title">
      <header className="board-workspace-header">
        <div className="board-workspace-title-group">
          <div className="board-workspace-primary-actions" aria-label="Board actions">
            <Link className="board-workspace-back-link" to={projectId ? `/projects/${projectId}` : '/projects'}>
              <BackToProjectIcon />
              Back to projects
            </Link>
            {board ? (
              <>
                {canManageColumns ? (
                  <ExpandingActionButton
                    className="board-column-add-action board-primary-action"
                    disabled={isColumnRefreshRequired}
                    displayLabel="Add Column"
                    label="Add column"
                    onClick={openCreateColumnModal}
                  >
                    <CreateColumnIcon />
                  </ExpandingActionButton>
                ) : null}
                {canManageStatuses ? (
                  <ExpandingActionButton
                    className="board-column-add-action board-primary-action"
                    displayLabel="Manage Statuses"
                    label="Manage statuses"
                    onClick={openStatusManagementModal}
                  >
                    <CreateStatusIcon />
                  </ExpandingActionButton>
                ) : null}
                {canCreateTasks ? (
                  <ExpandingActionButton
                    className="board-column-add-action board-primary-action"
                    disabled={isColumnRefreshRequired}
                    displayLabel="Add Task"
                    label="Add task"
                    onClick={() => openCreateTaskModal()}
                  >
                    <CreateTaskIcon />
                  </ExpandingActionButton>
                ) : null}
              </>
            ) : null}
          </div>
          <h1 id="board-workspace-title">{board?.name ?? 'Board'}</h1>
        </div>
        {board ? (
          <div className="board-workspace-toolbar">
            <div className="board-workspace-status-stack" aria-label="Board state">
              {board.isActive ? (
                <span className={`member-badge board-workspace-status board-status-${board.status?.toLowerCase() || 'unknown'}`}>
                  {formatBoardStatus(board.status)}
                </span>
              ) : null}
              <span className={`member-badge board-active-${board.isActive ? 'active' : 'inactive'}`}>
                {board.isActive ? 'Active' : 'Inactive'}
              </span>
            </div>
          </div>
        ) : null}
      </header>

      {searchParams.has('taskId') && !selectedTaskId ? (
        <p className="form-error" role="alert">This task link is invalid.</p>
      ) : null}

      {columnActionMessage ? (
        <p className="toast-notification board-column-notification" role="status">
          {columnActionMessage}
        </p>
      ) : null}

      {taskActionsUnavailableMessage ? (
        <p className="member-action-hint board-task-action-hint" role="note">
          {taskActionsUnavailableMessage}
        </p>
      ) : null}

      {columnActionError && !selectedTaskId ? (
        <div className="form-error board-column-error" role="alert">
          {columnActionError}
          {isColumnRefreshRequired ? (
            <button type="button" className="secondary-button" disabled={isRefreshingColumns} onClick={() => void handleRefreshColumnsRequest()}>
              {isRefreshingColumns ? 'Refreshing...' : 'Refresh columns'}
            </button>
          ) : null}
        </div>
      ) : null}

      {isLoading && !workspace ? (
        <LoadingState
          className="board-workspace-state"
          title="Loading board"
          message="Getting columns and tasks."
        />
      ) : null}

      {!isLoading && error ? (
        <ErrorState
          className="board-workspace-state"
          title="Board unavailable"
          message={error}
          onRetry={() => void reload()}
        />
      ) : null}

      {!isLoading && !error && workspace && columns.length === 0 ? (
        <section className="board-workspace-empty">
          <EmptyState
            className="board-workspace-state"
            title="No columns yet"
            message="Columns created for this board will appear here as task lanes."
            action={canManageColumns ? (
              <button type="button" onClick={openCreateColumnModal}>
                Add column
              </button>
            ) : undefined}
          />
        </section>
      ) : null}

      {!error && workspace && columns.length > 0 ? (
        <div
          className={[
            'board-column-scroll-frame',
            columnEdgeScrollDirection === 'left' ? 'is-scrolling-left' : '',
            columnEdgeScrollDirection === 'right' ? 'is-scrolling-right' : '',
          ].filter(Boolean).join(' ')}
        >
          <section
            ref={attachColumnBoard}
            className="board-column-board"
            aria-label="Board columns"
            onDragOver={handleColumnBoardDragOver}
            onPointerMove={handleColumnBoardPointerMove}
            onPointerLeave={stopColumnEdgeScroll}
          >
            {columns.map(column => {
              const tasks = sortByOrder(column.tasks)
              const laneClassName = [
                'board-column-lane',
                canManageColumns ? 'board-column-lane-draggable' : '',
                addedColumnId === column.id ? 'is-adding' : '',
                removingDeletedColumnId === column.id ? 'is-removing' : '',
                draggingColumnId === column.id ? 'is-dragging' : '',
                dragOverColumnId === column.id ? 'is-drop-target' : '',
                taskDropColumnId === column.id ? 'is-task-drop-target' : '',
                column.isActive === false ? 'is-inactive' : '',
                reorderingColumnId === column.id ? 'is-reordering' : '',
              ].filter(Boolean).join(' ')

              return (
                <section
                  className={laneClassName}
                  key={column.id}
                  aria-labelledby={`board-column-${column.id}`}
                  draggable={canManageColumns && !isColumnRefreshRequired && !reorderingColumnId && !draggingTaskId}
                  onDragStart={(event) => handleColumnDragStart(event, column)}
                  onDragOver={(event) => {
                    if (draggingTaskRef.current) {
                      handleTaskDragOver(event, column)
                    } else {
                      handleColumnDragOver(event, column)
                    }
                  }}
                  onDragLeave={() => {
                    if (dragOverColumnId === column.id) {
                      setDragOverColumnId(null)
                    }
                    if (taskDropColumnId === column.id) {
                      setTaskDropColumnId(null)
                    }
                  }}
                  onDrop={(event) => {
                    if (draggingTaskRef.current) {
                      void handleTaskDrop(event, column)
                    } else {
                      void handleColumnDrop(event, column)
                    }
                  }}
                  onDragEnd={handleColumnDragEnd}
                >
                  <header className="board-column-header">
                    <h2 id={`board-column-${column.id}`}>{column.name}</h2>
                    <span className="member-badge">{column.isActive === false ? 'Inactive' : 'Active'}</span>
                    <div className="board-column-meta-actions">
                      <span>{tasks.length} task{tasks.length === 1 ? '' : 's'}</span>
                      {canManageColumns ? (
                        <ColumnActionsMenu
                          column={column}
                          disabled={isUpdatingColumnLifecycle || isColumnRefreshRequired}
                          onActiveState={() => void handleColumnActiveState(column)}
                          onDelete={() => openDeleteColumnConfirmation(column)}
                          onEdit={() => openEditColumnModal(column)}
                        />
                      ) : null}
                    </div>
                  </header>
                  <div className="board-task-list" aria-label={`${column.name} tasks`}>
                    {tasks.length > 0 ? (
                      tasks.map(task => (
                        <BoardTaskCard
                          canMove={canCreateTasks && !isColumnRefreshRequired && task.isActive !== false && !movingTaskId}
                          isDragging={draggingTaskId === task.id}
                          key={task.id}
                          onDragEnd={handleTaskDragEnd}
                          onDragStart={handleTaskDragStart}
                          onOpen={openTaskDetails}
                          statuses={workspace.statuses}
                          task={task}
                        />
                      ))
                    ) : (
                      <EmptyColumnTasks
                        canAddTask={canCreateTasks && column.isActive !== false}
                        isColumnActive={column.isActive !== false}
                      />
                    )}
                    {canCreateTasks && column.isActive !== false ? (
                      <button
                        type="button"
                        className="board-task-add-button"
                        aria-label={`Add task to ${column.name}`}
                        title={`Add task to ${column.name}`}
                        disabled={isColumnRefreshRequired}
                        onClick={() => openCreateTaskModal(column.id)}
                      >
                        <AddTaskIcon />
                        <span>Add task</span>
                      </button>
                    ) : null}
                  </div>
                </section>
              )
            })}
          </section>
        </div>
      ) : null}

      {columnFormMode ? (
        <ColumnFormModal
          column={columnFormMode === 'edit' ? editingColumn : null}
          isSaving={isSavingColumn}
          onClose={closeColumnFormModal}
          onSubmit={handleColumnFormSubmit}
        />
      ) : null}

      {deletingColumn ? (
        <div className="modal-backdrop" role="presentation">
          <section
            className="create-project-modal column-delete-modal"
            role="alertdialog"
            aria-modal="true"
            aria-labelledby="column-delete-title"
          >
            <div className="modal-header">
              <div>
                <p className="eyebrow">Board columns</p>
                <h2 id="column-delete-title">Delete column</h2>
              </div>
            </div>
            <p>
              Permanently delete <strong>{deletingColumn.name}</strong>? This process is irreversible and is only allowed when the inactive column contains no tasks.
            </p>
            {deleteColumnError ? (
              <p className="form-error" role="alert">
                {deleteColumnError}
              </p>
            ) : null}
            <div className="form-actions">
              <button type="button" className="danger-button" disabled={isDeletingColumn} onClick={() => void handleDeleteColumnConfirm()}>
                {isDeletingColumn ? 'Deleting...' : 'Delete'}
              </button>
              <button type="button" className="cancel-button" disabled={isDeletingColumn} onClick={closeDeleteColumnConfirmation}>
                Cancel
              </button>
            </div>
          </section>
        </div>
      ) : null}

      {taskFormColumnId ? (
        <TaskFormModal
          columns={columns}
          initialColumnId={taskFormColumnId}
          initialTask={null}
          isSaving={isSavingTask}
          onClose={closeTaskFormModal}
          onSubmit={handleTaskFormSubmit}
          projectId={projectId ?? ''}
          statuses={statuses}
        />
      ) : null}

      {selectedTaskId && boardId && (!taskWorkspaceUnavailable || isTaskDrawerPreserved) ? (
        <TaskDetailsDrawer
          commentRefreshRevision={commentRefreshRevision}
          key={`${boardId}:${selectedTaskId}`}
          boardId={boardId}
          canEdit={canCreateTasks && !error && !taskWorkspaceUnavailable}
          onDraftDirtyChange={handleTaskDraftDirtyChange}
          onCommentWorkChange={handleCommentWorkChange}
          columns={columns}
          columnRefreshError={columnActionError}
          isColumnRefreshRequired={isColumnRefreshRequired}
          isRefreshingColumns={isRefreshingColumns}
          isSaving={isSavingTask}
          onClose={() => {
            // The drawer has already confirmed discarding any pending work.
            taskDraftDirty.current = false
            commentWorkPending.current = false
            setSelectedTaskId(null)
          }}
          onEditStart={() => {
            if (!isColumnRefreshRequired) {
              setColumnActionError('')
            }
            setColumnActionMessage('')
          }}
          onActiveState={handleTaskActiveState}
          onDelete={handlePermanentTaskDelete}
          onRefreshColumns={handleRefreshColumnsRequest}
          onSubmit={(task, values) => handleTaskFormSubmit(values, task)}
          projectId={projectId ?? ''}
          statuses={statuses}
          taskId={selectedTaskId}
          refreshRevision={taskRefreshRevision}
        />
      ) : null}

      {isStatusManagementOpen ? (
        <StatusManagementModal
          actionError={statusActionError}
          actionMessage={statusActionMessage}
          addedStatusId={addedStatusId}
          canManageStatuses={canManageStatuses}
          closingDeletedStatusId={closingDeletedStatusId}
          deletingStatus={deletingStatus}
          deleteStatusError={deleteStatusError}
          editingStatus={editingStatus}
          isDeleting={isDeletingStatus}
          isRefreshing={isRefreshingStatuses}
          isRefreshRequired={isStatusRefreshRequired}
          isSaving={isSavingStatus}
          isUpdatingLifecycle={isUpdatingStatusLifecycle}
          removingDeletedStatusId={removingDeletedStatusId}
          onCancelDelete={closeDeleteStatusConfirmation}
          onCancelEdit={() => setEditingStatus(null)}
          onClose={closeStatusManagementModal}
          onConfirmDelete={handleDeleteStatusConfirm}
          onDelete={openDeleteStatusConfirmation}
          onActiveState={handleStatusActiveState}
          onReorder={handleStatusReorder}
          onEdit={startEditStatus}
          onRefresh={handleRefreshStatusesRequest}
          onSubmit={handleStatusFormSubmit}
          statuses={statuses}
        />
      ) : null}
    </main>
  )
}
