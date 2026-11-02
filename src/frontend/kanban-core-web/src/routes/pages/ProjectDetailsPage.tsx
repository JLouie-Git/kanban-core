import { ActivityHistoryAction } from '../../activities/ActivityHistory'
import { MarkdownRenderer } from '../../components/MarkdownRenderer'
import { MarkdownEditor } from '../../components/MarkdownEditor'
import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
  type FormEvent,
} from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import {
  createBoard,
  deactivateBoard,
  getBoardDrawerDetails,
  getProjectBoardList,
  reactivateBoard,
  updateBoard,
  type BoardDrawerDetails,
  type CreateBoardRequest,
  type ProjectBoard,
  type ProjectBoardsPage,
} from '../../boards/boardApi'
import {
  BOARD_DESCRIPTION_MAX_LENGTH,
  BOARD_NAME_MAX_LENGTH,
  formatDateInputValue,
  getBoardStartDateMinimumValue,
  getBoardFormValidationErrors,
  getBoardScheduleFormPayload,
  toReadableBoardResourceMutationError,
  type BoardFormErrors,
  type BoardScheduleFormState,
} from '../../boards/boardForms'
import {
  deactivateProject,
  getProjectDetails,
  reactivateProject,
  transferProjectOwner,
  type ProjectDetails,
} from '../../projects/projectsApi'
import {
  getProjectOwnerTransferCandidates,
  type AvailableProjectUser,
  type AvailableProjectUsersPage,
} from '../../projects/projectMembersApi'
import { ProjectMembersSection, type ProjectMembersSectionHandle } from '../../projects/ProjectMembersSection'
import { useRequestMutation, useRequestQuery } from '../../lib/requestState'

type LifecycleAction = 'deactivate' | 'reactivate'
type BoardLifecycleAction = 'deactivate' | 'reactivate'
const OWNERSHIP_CANDIDATE_PAGE_SIZE = 5
const PROJECT_BOARDS_PAGE_SIZE = 20
const PROJECT_BOARDS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const

type LoadProjectOptions = {
  preserveCurrentProject?: boolean
}

export type ProjectBoardsSectionHandle = {
  openCreateBoardModal: () => void
}

function toReadableProjectDetailsError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view this project.'
    }

    if (error.status === 404) {
      return 'This project could not be loaded.'
    }

    return error.message || 'Unable to load this project. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function formatScheduleDate(value: string | null | undefined) {
  return value ? new Date(value).toLocaleDateString(undefined, { timeZone: 'UTC' }) : 'Not set'
}

function formatTimestampDate(value: string | null | undefined) {
  return value ? new Date(value).toLocaleDateString() : 'Not set'
}

function getBoardDrawerFormState(board: BoardDrawerDetails): BoardScheduleFormState {
  return {
    name: board.name,
    description: board.description ?? '',
    startDate: formatDateInputValue(board.startDate),
    endDate: formatDateInputValue(board.endDate),
  }
}

function getReadableBoardMutationError(error: unknown, fallback: string) {
  return toReadableBoardResourceMutationError(error, 'board', fallback)
}

function isBoardDetailsRefreshRequiredError(error: unknown) {
  if (!(error instanceof ApiError)) {
    return false
  }

  const message = error.message.trim().toLowerCase()

  if (message.includes('board') && (message.includes('inactive') || message.includes('active'))) {
    return true
  }

  if (error.status !== 409) {
    return false
  }

  return (
    message.includes('modified') ||
    message.includes('stale') ||
    message.includes('version') ||
    message.includes('concurrency')
  )
}

function isProjectInactiveBoardActionError(error: unknown) {
  return (
    error instanceof ApiError &&
    error.status === 409 &&
    error.message.trim().toLowerCase().includes('project') &&
    error.message.trim().toLowerCase().includes('inactive')
  )
}

function isProjectStateRefreshRequiredBoardActionError(error: unknown) {
  return (
    isProjectInactiveBoardActionError(error) ||
    (error instanceof ApiError && error.status === 404)
  )
}

function getOwnerLabel(project: ProjectDetails) {
  return (
    project.owner.displayName?.trim() ||
    project.owner.userName?.trim() ||
    project.owner.email?.trim() ||
    project.owner.userId
  )
}

function toReadableLifecycleError(error: unknown) {
  if (error instanceof ApiError) {
    return error.message || 'Unable to update this project. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function toReadableMemberTransferError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to transfer this project.'
    }

    if (error.status === 404) {
      return 'This project or member could not be found.'
    }

    if (error.status === 409) {
      return error.message || 'This ownership transfer conflicts with the current project state.'
    }

    return error.message || 'Unable to transfer ownership. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function isConcurrencyProjectError(error: unknown) {
  return (
    error instanceof ApiError &&
    error.status === 409 &&
    error.message.trim().toLowerCase().includes('modified')
  )
}

function EditProjectIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M12 20h9" />
      <path d="M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z" />
    </svg>
  )
}

function DeactivateProjectIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <circle cx="12" cy="12" r="9" />
      <path d="M8 12h8" />
    </svg>
  )
}

function ConfirmActionIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="m20 6-11 11-5-5" />
    </svg>
  )
}

function CancelActionIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M18 6 6 18" />
      <path d="m6 6 12 12" />
    </svg>
  )
}

function ReactivateProjectIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M20 6v5h-5" />
      <path d="M4 18v-5h5" />
      <path d="M18.2 10A7 7 0 0 0 6.5 6.8L4 9" />
      <path d="M5.8 14A7 7 0 0 0 17.5 17.2L20 15" />
    </svg>
  )
}

function getBoardLifecycleActionLabel(action: BoardLifecycleAction) {
  return action === 'deactivate' ? 'Deactivate' : 'Reactivate'
}

function getBoardLifecycleActionPastTense(action: BoardLifecycleAction) {
  return action === 'deactivate' ? 'deactivated' : 'reactivated'
}

function RefreshBoardDetailsIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M20 6v5h-5" />
      <path d="M4 18v-5h5" />
      <path d="M18.2 10A7 7 0 0 0 6.5 6.8L4 9" />
      <path d="M5.8 14A7 7 0 0 0 17.5 17.2L20 15" />
    </svg>
  )
}

function BackToProjectsIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M19 12H5" />
      <path d="m12 19-7-7 7-7" />
    </svg>
  )
}

function AddMemberIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2" />
      <circle cx="8.5" cy="7" r="4" />
      <path d="M20 8v6" />
      <path d="M23 11h-6" />
    </svg>
  )
}

function ProjectOverviewIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M4 5h16" />
      <path d="M4 12h16" />
      <path d="M4 19h10" />
    </svg>
  )
}

function ProjectMembersIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2" />
      <circle cx="9" cy="7" r="4" />
      <path d="M22 21v-2a4 4 0 0 0-3-3.87" />
      <path d="M16 3.13a4 4 0 0 1 0 7.75" />
    </svg>
  )
}

function ProjectBoardsIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <rect x="3" y="4" width="18" height="16" rx="2" />
      <path d="M9 4v16" />
      <path d="M15 4v16" />
      <path d="M6 8h1" />
      <path d="M12 12h1" />
      <path d="M18 16h1" />
    </svg>
  )
}

function CreateBoardIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <rect x="3" y="4" width="18" height="16" rx="2" />
      <path d="M9 4v16" />
      <path d="M15 4v16" />
      <path d="M12 9v6" />
      <path d="M9 12h6" />
    </svg>
  )
}

function BoardStartDateIcon() {
  return (
    <svg className="board-meta-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d="M8 2v4" />
      <path d="M16 2v4" />
      <rect x="3" y="5" width="18" height="16" rx="2" />
      <path d="M3 10h18" />
      <path d="M8 14h3" />
    </svg>
  )
}

function BoardEndDateIcon() {
  return (
    <svg className="board-meta-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d="M5 22V4" />
      <path d="M5 4h12l-2 4 2 4H5" />
    </svg>
  )
}

function BoardTaskCountIcon() {
  return (
    <svg className="board-meta-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <rect x="3" y="4" width="18" height="16" rx="2" />
      <path d="m8 10 1.5 1.5L12 8" />
      <path d="M14 10h4" />
      <path d="m8 16 1.5 1.5L12 14" />
      <path d="M14 16h4" />
    </svg>
  )
}

function OwnershipProjectTokenIcon() {
  return (
    <svg
      className="ownership-transfer-highlight-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <rect x="3" y="4" width="18" height="16" rx="2" />
      <path d="M8 8h8" />
      <path d="M8 12h5" />
      <path d="M8 16h7" />
    </svg>
  )
}

function OwnershipPersonTokenIcon() {
  return (
    <svg
      className="ownership-transfer-highlight-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <circle cx="12" cy="8" r="4" />
      <path d="M4 21a8 8 0 0 1 16 0" />
    </svg>
  )
}

function getMemberTransferLabel(member: AvailableProjectUser) {
  return (
    member.displayName?.trim() ||
    member.email.trim() ||
    member.id
  )
}

function toReadableBoardsError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view these boards.'
    }

    if (error.status === 404) {
      return 'Boards could not be loaded for this project.'
    }

    return error.message || 'Unable to load project boards. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function formatBoardStatus(value: string) {
  const normalized = typeof value === 'string' ? value.trim() : ''

  if (!normalized) {
    return 'Unknown'
  }

  return normalized
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
}

function getBoardStatusClassName(board: Pick<ProjectBoard, 'status'>) {
  const statusClassName = typeof board.status === 'string'
    ? board.status.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-')
    : ''

  return `member-badge board-status-${statusClassName || 'unknown'}`
}

function formatTaskCount(value: number) {
  const taskCount = Math.max(0, value)

  return `${taskCount} task${taskCount === 1 ? '' : 's'}`
}

function getBoardPaginationLabel(boardsPage: ProjectBoardsPage) {
  if (boardsPage.totalCount === 0) {
    return 'No boards'
  }

  return `Page ${boardsPage.pageNumber} of ${boardsPage.totalPages} - ${boardsPage.totalCount} board${boardsPage.totalCount === 1 ? '' : 's'}`
}

function BoardFormModal({
  onClose,
  onProjectRefresh,
  onSaved,
  projectId,
}: {
  onClose: () => void
  onProjectRefresh?: () => Promise<boolean>
  onSaved: () => void
  projectId: string
}) {
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [startDate, setStartDate] = useState('')
  const [endDate, setEndDate] = useState('')
  const [errors, setErrors] = useState<BoardFormErrors>({})
  const boardMutation = useRequestMutation<CreateBoardRequest, unknown>({
    getErrorMessage: (error) => getReadableBoardMutationError(error, 'Unable to create board. Please try again.'),
    mutate: async (request) => createBoard(projectId, request),
  })
  const isSubmitting = boardMutation.isPending
  const boardStartDateMinimumValue = getBoardStartDateMinimumValue()
  const boardEndDateMinimumValue = startDate || boardStartDateMinimumValue

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    const validationErrors = getBoardFormValidationErrors(name, description, startDate, endDate, {
      minEndDate: startDate || undefined,
      minStartDate: boardStartDateMinimumValue,
    })

    if (Object.keys(validationErrors).length > 0) {
      setErrors(validationErrors)
      return
    }

    setErrors({})

    const request = getBoardScheduleFormPayload({
      name,
      description,
      startDate,
      endDate,
    })

    try {
      await boardMutation.run(request)
      onSaved()
    } catch (error) {
      setErrors({
        form: getReadableBoardMutationError(error, 'Unable to create board. Please try again.'),
      })
      if (isProjectStateRefreshRequiredBoardActionError(error)) {
        void onProjectRefresh?.()
      }
    }
  }

  return (
    <div className="modal-backdrop" role="presentation">
      <section
        className="create-project-modal board-form-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="board-form-title"
      >
        <div className="modal-header">
          <div>
            <p className="eyebrow">Project boards</p>
            <h2 id="board-form-title">Create board</h2>
          </div>
        </div>

        <form className="login-form project-form" noValidate onSubmit={handleSubmit}>
          {errors.form ? (
            <p className="form-error" role="alert">
              {errors.form}
            </p>
          ) : null}

          <div className="form-field">
            <label htmlFor="board-name">Board name</label>
            <input
              id="board-name"
              type="text"
              name="name"
              value={name}
              maxLength={BOARD_NAME_MAX_LENGTH}
              disabled={isSubmitting}
              aria-invalid={Boolean(errors.name)}
              aria-describedby={errors.name ? 'board-name-error' : undefined}
              onChange={(event) => {
                setName(event.target.value)
                setErrors(currentErrors => ({ ...currentErrors, name: undefined, form: undefined }))
              }}
            />
            {errors.name ? (
              <p id="board-name-error" className="field-error">
                {errors.name}
              </p>
            ) : null}
          </div>

          <div className="form-field">
            <label htmlFor="board-description">Board description</label>
            <MarkdownEditor
              id="board-description"
              name="description"
              value={description}
              maxLength={BOARD_DESCRIPTION_MAX_LENGTH}
              disabled={isSubmitting}
              aria-invalid={Boolean(errors.description)}
              aria-describedby={errors.description ? 'board-description-error' : undefined}
              onChange={(event) => {
                setDescription(event.target.value)
                setErrors(currentErrors => ({ ...currentErrors, description: undefined, form: undefined }))
              }}
            />
            {errors.description ? (
              <p id="board-description-error" className="field-error">
                {errors.description}
              </p>
            ) : null}
          </div>

          <div className="project-date-fields">
            <div className="form-field project-date-field">
              <label htmlFor="board-start-date">Start date</label>
              <input
                id="board-start-date"
                type="date"
                name="startDate"
                value={startDate}
                min={boardStartDateMinimumValue}
                disabled={isSubmitting}
                aria-invalid={Boolean(errors.startDate)}
                aria-describedby={errors.startDate ? 'board-start-date-error' : undefined}
                onChange={(event) => {
                  setStartDate(event.target.value)
                  setErrors(currentErrors => ({
                    ...currentErrors,
                    startDate: undefined,
                    endDate: undefined,
                    form: undefined,
                  }))
                }}
              />
              <p id="board-start-date-error" className="field-error project-date-error">
                {errors.startDate}
              </p>
            </div>

            <div className="form-field project-date-field">
              <label htmlFor="board-end-date">End date</label>
              <input
                id="board-end-date"
                type="date"
                name="endDate"
                value={endDate}
                min={boardEndDateMinimumValue}
                disabled={isSubmitting}
                aria-invalid={Boolean(errors.endDate)}
                aria-describedby={errors.endDate ? 'board-end-date-error' : undefined}
                onChange={(event) => {
                  setEndDate(event.target.value)
                  setErrors(currentErrors => ({
                    ...currentErrors,
                    startDate: undefined,
                    endDate: undefined,
                    form: undefined,
                  }))
                }}
              />
              <p id="board-end-date-error" className="field-error project-date-error">
                {errors.endDate}
              </p>
            </div>
          </div>

          <div className="form-actions">
            <button type="submit" disabled={isSubmitting}>
              {isSubmitting ? 'Creating board...' : 'Create board'}
            </button>
            <button
              type="button"
              className="cancel-button"
              disabled={isSubmitting}
              onClick={onClose}
            >
              Cancel
            </button>
          </div>
        </form>
      </section>
    </div>
  )
}

const ProjectBoardsSection = forwardRef<ProjectBoardsSectionHandle, {
  canManageBoards?: boolean
  onProjectBackgroundRefresh?: () => Promise<boolean>
  onProjectRefresh?: () => Promise<boolean>
  projectId?: string
}>(function ProjectBoardsSection({
  canManageBoards = false,
  onProjectBackgroundRefresh,
  onProjectRefresh,
  projectId,
}, ref) {
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(PROJECT_BOARDS_PAGE_SIZE)
  const [isCreateBoardModalOpen, setIsCreateBoardModalOpen] = useState(false)
  const [selectedBoard, setSelectedBoard] = useState<ProjectBoard | null>(null)
  const [selectedBoardDetails, setSelectedBoardDetails] = useState<BoardDrawerDetails | null>(null)
  const [boardDrawerForm, setBoardDrawerForm] = useState<BoardScheduleFormState | null>(null)
  const [boardDrawerErrors, setBoardDrawerErrors] = useState<BoardFormErrors>({})
  const [loadingBoardId, setLoadingBoardId] = useState<string | null>(null)
  const [boardActionError, setBoardActionError] = useState('')
  const [boardActionMessage, setBoardActionMessage] = useState('')
  const [isSavingBoardDrawer, setIsSavingBoardDrawer] = useState(false)
  const [isBoardDrawerEditing, setIsBoardDrawerEditing] = useState(false)
  const [isBoardDetailsRefreshRequired, setIsBoardDetailsRefreshRequired] = useState(false)
  const [isRefreshingBoardDetails, setIsRefreshingBoardDetails] = useState(false)
  const [boardLifecycleAction, setBoardLifecycleAction] = useState<BoardLifecycleAction | null>(null)
  const [boardLifecycleTarget, setBoardLifecycleTarget] = useState<ProjectBoard | BoardDrawerDetails | null>(null)
  const [isUpdatingBoardLifecycle, setIsUpdatingBoardLifecycle] = useState(false)
  const boardListParamsRef = useRef({ pageNumber, pageSize })
  const selectedBoardRef = useRef<ProjectBoard | null>(null)
  const selectedBoardDetailsRef = useRef<BoardDrawerDetails | null>(null)
  const loadingBoardIdRef = useRef<string | null>(null)
  const boardDetailsLoadRequestIdRef = useRef(0)
  const boardDetailsLoadRequestRef = useRef<{ boardId: string, requestId: number } | null>(null)
  const boardDetailsRefreshRequestIdRef = useRef(0)
  const boardDetailsRefreshRequestRef = useRef<{ boardId: string, requestId: number } | null>(null)
  const boardSaveRequestIdRef = useRef(0)
  const boardStartDateMinimumValue = getBoardStartDateMinimumValue()
  const boardSaveRequestRef = useRef<{ boardId: string, requestId: number } | null>(null)
  const boardLifecycleRequestIdRef = useRef(0)
  const boardLifecycleRequestRef = useRef<{ boardId: string, requestId: number } | null>(null)
  const previousCanManageBoardsRef = useRef(canManageBoards)
  const preserveBoardDrawerOnPermissionLossRef = useRef(false)

  useEffect(() => {
    selectedBoardRef.current = selectedBoard
  }, [selectedBoard])

  useEffect(() => {
    selectedBoardDetailsRef.current = selectedBoardDetails
  }, [selectedBoardDetails])

  useEffect(() => {
    loadingBoardIdRef.current = loadingBoardId
  }, [loadingBoardId])

  const loadBoards = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    boardListParamsRef.current = { pageNumber, pageSize }

    return getProjectBoardList(projectId, pageNumber, pageSize)
  }, [pageNumber, pageSize, projectId])
  const {
    data: boardsPage,
    error,
    isLoading,
    reload,
  } = useRequestQuery<ProjectBoardsPage>({
    clearDataOnLoad: true,
    enabled: Boolean(projectId),
    getErrorMessage: toReadableBoardsError,
    load: loadBoards,
  })
  const boards = boardsPage?.items ?? []
  const hasBoards = boards.length > 0
  const showsPagination = Boolean(!error && boardsPage && boardsPage.totalCount > 0)
  const selectedBoardStatusSource = selectedBoardDetails ?? selectedBoard
  const selectedBoardStartDateValue = selectedBoardDetails
    ? formatDateInputValue(selectedBoardDetails.startDate)
    : ''
  const selectedBoardEndDateValue = selectedBoardDetails
    ? formatDateInputValue(selectedBoardDetails.endDate)
    : ''
  const boardDrawerStartDateMinimumValue = selectedBoardStartDateValue && selectedBoardStartDateValue < boardStartDateMinimumValue
    ? selectedBoardStartDateValue
    : boardStartDateMinimumValue
  const boardDrawerEndDateMinimumTarget = boardDrawerForm?.startDate || boardStartDateMinimumValue
  const boardDrawerEndDateMinimumValue = selectedBoardEndDateValue && selectedBoardEndDateValue < boardDrawerEndDateMinimumTarget
    ? selectedBoardEndDateValue
    : boardDrawerEndDateMinimumTarget

  const reloadBoardListForParams = useCallback(async (params: { pageNumber: number, pageSize: number }) => {
    if (
      boardListParamsRef.current.pageNumber !== params.pageNumber ||
      boardListParamsRef.current.pageSize !== params.pageSize
    ) {
      return null
    }

    return reload()
  }, [reload])

  useEffect(() => {
    if (previousCanManageBoardsRef.current === canManageBoards) {
      return
    }

    previousCanManageBoardsRef.current = canManageBoards

    if (!projectId) {
      return
    }

    void reloadBoardListForParams(boardListParamsRef.current)
  }, [canManageBoards, projectId, reloadBoardListForParams])

  const openCreateBoardModal = useCallback(() => {
    if (!projectId || !canManageBoards) {
      return
    }

    setBoardActionError('')
    setBoardActionMessage('')
    setIsCreateBoardModalOpen(true)
  }, [canManageBoards, projectId])

  useImperativeHandle(ref, () => ({
    openCreateBoardModal,
  }), [openCreateBoardModal])

  async function openBoardDrawer(board: ProjectBoard) {
    if (!projectId || loadingBoardId) {
      return
    }

    setBoardActionError('')
    setBoardActionMessage('')
    setIsSavingBoardDrawer(false)
    boardSaveRequestRef.current = null
    setIsRefreshingBoardDetails(false)
    boardDetailsRefreshRequestRef.current = null
    setIsBoardDetailsRefreshRequired(false)
    setBoardLifecycleAction(null)
    setBoardLifecycleTarget(null)
    setSelectedBoard(board)
    setSelectedBoardDetails(null)
    setLoadingBoardId(board.id)
    boardDetailsLoadRequestIdRef.current += 1
    const loadRequestId = boardDetailsLoadRequestIdRef.current
    boardDetailsLoadRequestRef.current = { boardId: board.id, requestId: loadRequestId }
    const isCurrentDetailsLoadRequest = () =>
      boardDetailsLoadRequestRef.current?.boardId === board.id &&
      boardDetailsLoadRequestRef.current.requestId === loadRequestId

    try {
      const boardDetails = await getBoardDrawerDetails(projectId, board.id)

      if (!isCurrentDetailsLoadRequest()) {
        return
      }

      setSelectedBoardDetails(boardDetails)
      setBoardDrawerForm(getBoardDrawerFormState(boardDetails))
      setBoardDrawerErrors({})
      setIsBoardDrawerEditing(false)
      setIsBoardDetailsRefreshRequired(false)
    } catch (error) {
      if (isCurrentDetailsLoadRequest()) {
        setBoardActionError(getReadableBoardMutationError(error, 'Unable to load board details. Please try again.'))
        if (isProjectInactiveBoardActionError(error) || (error instanceof ApiError && error.status === 404)) {
          void onProjectRefresh?.()
        }
        setSelectedBoard(null)
        setBoardDrawerForm(null)
      }
    } finally {
      if (isCurrentDetailsLoadRequest() && loadingBoardIdRef.current === board.id) {
        setLoadingBoardId(null)
        boardDetailsLoadRequestRef.current = null
      }
    }
  }

  async function handleBoardDrawerSave(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (
      !projectId ||
      !canManageBoards ||
      !isBoardDrawerEditing ||
      !selectedBoardDetails ||
      !boardDrawerForm ||
      isBoardDetailsRefreshRequired ||
      isSavingBoardDrawer
    ) {
      return
    }

    const validationErrors = getBoardFormValidationErrors(
      boardDrawerForm.name,
      boardDrawerForm.description,
      boardDrawerForm.startDate,
      boardDrawerForm.endDate,
      {
        currentEndDate: formatDateInputValue(selectedBoardDetails.endDate),
        currentStartDate: formatDateInputValue(selectedBoardDetails.startDate),
        minEndDate: boardDrawerForm.startDate || undefined,
        minStartDate: boardStartDateMinimumValue,
      },
    )

    if (Object.keys(validationErrors).length > 0) {
      setBoardDrawerErrors(validationErrors)
      return
    }

    setBoardActionError('')
    setBoardActionMessage('')
    setBoardDrawerErrors({})
    setIsSavingBoardDrawer(true)

    const savingBoardId = selectedBoardDetails.id
    const savingBoardListParams = boardListParamsRef.current
    boardSaveRequestIdRef.current += 1
    const savingRequestId = boardSaveRequestIdRef.current
    boardSaveRequestRef.current = { boardId: savingBoardId, requestId: savingRequestId }
    const isCurrentSaveRequest = () =>
      boardSaveRequestRef.current?.boardId === savingBoardId &&
      boardSaveRequestRef.current.requestId === savingRequestId
    const updatedBoard = {
      ...getBoardScheduleFormPayload(boardDrawerForm),
      version: selectedBoardDetails.version,
    }

    try {
      await updateBoard(projectId, savingBoardId, updatedBoard)
    } catch (error) {
      if (isCurrentSaveRequest() && selectedBoardDetailsRef.current?.id === savingBoardId) {
        const errorMessage = getReadableBoardMutationError(error, 'Unable to update board. Please try again.')
        const requiresProjectRefresh = isProjectStateRefreshRequiredBoardActionError(error)
        const requiresBoardDetailsRefresh = isBoardDetailsRefreshRequiredError(error)
        setBoardDrawerErrors(requiresProjectRefresh || requiresBoardDetailsRefresh
          ? {}
          : { form: errorMessage })
        if (requiresProjectRefresh) {
          setIsBoardDetailsRefreshRequired(true)
          setBoardActionError(`${errorMessage} Refreshing project details.`)
          void onProjectRefresh?.()
        }
        if (requiresBoardDetailsRefresh) {
          setIsBoardDetailsRefreshRequired(true)
          setBoardActionError(errorMessage)
        }
        setIsSavingBoardDrawer(false)
        boardSaveRequestRef.current = null
      }

      return
    }

    if (!isCurrentSaveRequest()) {
      void reloadBoardListForParams(savingBoardListParams)
      return
    }

    if (selectedBoardDetailsRef.current?.id !== savingBoardId) {
      if (isCurrentSaveRequest()) {
        setIsSavingBoardDrawer(false)
        boardSaveRequestRef.current = null
      }
      void reloadBoardListForParams(savingBoardListParams)
      return
    }

    setSelectedBoardDetails(currentDetails => currentDetails
      ? currentDetails.id === savingBoardId
        ? {
        ...currentDetails,
        name: updatedBoard.name,
        description: updatedBoard.description,
        startDate: updatedBoard.startDate,
        endDate: updatedBoard.endDate,
      }
        : currentDetails
      : currentDetails)
    setSelectedBoard(currentBoard => currentBoard
      ? currentBoard.id === savingBoardId
        ? {
          ...currentBoard,
          name: updatedBoard.name,
          startDate: updatedBoard.startDate,
          endDate: updatedBoard.endDate,
        }
        : currentBoard
      : currentBoard)
    setBoardActionMessage('Board updated.')
    setIsBoardDrawerEditing(false)

    try {
      const refreshedBoard = await getBoardDrawerDetails(projectId, savingBoardId)

      if (!isCurrentSaveRequest() || selectedBoardDetailsRef.current?.id !== savingBoardId) {
        return
      }

      setSelectedBoardDetails(currentDetails => {
        if (currentDetails?.id === savingBoardId) {
          setBoardDrawerForm(getBoardDrawerFormState(refreshedBoard))
          setIsBoardDetailsRefreshRequired(false)

          return refreshedBoard
        }

        return currentDetails
      })
      setSelectedBoard(currentBoard => currentBoard
        ? currentBoard.id === savingBoardId
          ? {
          ...currentBoard,
          name: refreshedBoard.name,
          startDate: refreshedBoard.startDate,
          endDate: refreshedBoard.endDate,
          status: refreshedBoard.status,
          isActive: refreshedBoard.isActive,
        }
          : currentBoard
        : currentBoard)
    } catch (error) {
      if (isCurrentSaveRequest() && selectedBoardDetailsRef.current?.id === savingBoardId) {
        setIsBoardDetailsRefreshRequired(true)
        setBoardActionError(
          `Board updated, but board details could not be refreshed. ${getReadableBoardMutationError(
            error,
            'Please reopen the board details before making another change.',
          )}`,
        )
      }
    } finally {
      const didReloadBoards = await reloadBoardListForParams(savingBoardListParams)

      if (didReloadBoards === false && isCurrentSaveRequest() && selectedBoardDetailsRef.current?.id === savingBoardId) {
        setBoardActionError(currentError =>
          currentError ||
          'Board updated, but the board list could not be refreshed. Please refresh the board list.',
        )
      }

      if (selectedBoardDetailsRef.current?.id === savingBoardId) {
        if (isCurrentSaveRequest()) {
          setIsSavingBoardDrawer(false)
          boardSaveRequestRef.current = null
        }
      }
    }
  }

  function resetBoardDrawerForm() {
    if (!selectedBoardDetails) {
      return
    }

    setBoardDrawerForm(getBoardDrawerFormState(selectedBoardDetails))
    setBoardDrawerErrors({})
    setIsBoardDrawerEditing(false)
  }

  async function refreshBoardDrawerDetails() {
    if (!projectId || !selectedBoardDetails || isRefreshingBoardDetails) {
      return
    }

    const refreshingBoardId = selectedBoardDetails.id
    const refreshingBoardListParams = boardListParamsRef.current
    boardDetailsRefreshRequestIdRef.current += 1
    const refreshRequestId = boardDetailsRefreshRequestIdRef.current
    boardDetailsRefreshRequestRef.current = { boardId: refreshingBoardId, requestId: refreshRequestId }
    const isCurrentDetailsRefreshRequest = () =>
      boardDetailsRefreshRequestRef.current?.boardId === refreshingBoardId &&
      boardDetailsRefreshRequestRef.current.requestId === refreshRequestId

    setIsRefreshingBoardDetails(true)
    setBoardActionError('')
    setBoardDrawerErrors({})

    try {
      const refreshedBoard = await getBoardDrawerDetails(projectId, refreshingBoardId)

      if (!isCurrentDetailsRefreshRequest()) {
        return
      }

      setSelectedBoardDetails(refreshedBoard)
      setBoardDrawerForm(getBoardDrawerFormState(refreshedBoard))
      setSelectedBoard(currentBoard => currentBoard
        ? currentBoard.id === refreshingBoardId
          ? {
          ...currentBoard,
          name: refreshedBoard.name,
          startDate: refreshedBoard.startDate,
          endDate: refreshedBoard.endDate,
          status: refreshedBoard.status,
          isActive: refreshedBoard.isActive,
        }
          : currentBoard
        : currentBoard)
      setIsBoardDrawerEditing(false)
      setIsBoardDetailsRefreshRequired(false)
      const didReloadBoards = await reloadBoardListForParams(refreshingBoardListParams)

      if (didReloadBoards === false && isCurrentDetailsRefreshRequest()) {
        setBoardActionError('Board details refreshed, but the board list could not be refreshed. Please refresh the board list.')
      }
    } catch (error) {
      if (isCurrentDetailsRefreshRequest()) {
        const errorMessage = getReadableBoardMutationError(
          error,
          'Unable to refresh board details. Please try again before making another change.',
        )
        setBoardActionError(errorMessage)
        if (isProjectStateRefreshRequiredBoardActionError(error)) {
          setBoardActionError(`${errorMessage} Refreshing project details.`)
          void onProjectRefresh?.()
        }
      }
    } finally {
      if (isCurrentDetailsRefreshRequest()) {
        setIsRefreshingBoardDetails(false)
        boardDetailsRefreshRequestRef.current = null
      }
    }
  }

  function closeBoardFormModal() {
    if (loadingBoardId) {
      return
    }

    setIsCreateBoardModalOpen(false)
  }

  const closeBoardDrawer = useCallback(() => {
    if (isCreateBoardModalOpen || boardLifecycleAction || isUpdatingBoardLifecycle) {
      return
    }

    setSelectedBoard(null)
    setSelectedBoardDetails(null)
    setBoardDrawerForm(null)
    setBoardDrawerErrors({})
    setBoardActionError('')
    setIsBoardDrawerEditing(false)
    setIsBoardDetailsRefreshRequired(false)
    setLoadingBoardId(null)
    boardDetailsLoadRequestRef.current = null
    setIsSavingBoardDrawer(false)
    boardSaveRequestRef.current = null
    setIsRefreshingBoardDetails(false)
    boardDetailsRefreshRequestRef.current = null
    setIsUpdatingBoardLifecycle(false)
    boardLifecycleRequestRef.current = null
    setBoardLifecycleAction(null)
    setBoardLifecycleTarget(null)
  }, [boardLifecycleAction, isCreateBoardModalOpen, isUpdatingBoardLifecycle])

  useEffect(() => {
    if (canManageBoards) {
      preserveBoardDrawerOnPermissionLossRef.current = false
      return
    }

    const shouldCloseBoardDrawer =
      Boolean(selectedBoardRef.current) &&
      !preserveBoardDrawerOnPermissionLossRef.current

    const cleanupTimer = window.setTimeout(() => {
      setIsCreateBoardModalOpen(false)

      if (shouldCloseBoardDrawer) {
        closeBoardDrawer()
      }

      preserveBoardDrawerOnPermissionLossRef.current = false
    }, 0)

    return () => window.clearTimeout(cleanupTimer)
  }, [canManageBoards, closeBoardDrawer])

  useEffect(() => {
    if (!selectedBoard) {
      return undefined
    }

    function handleBoardDrawerKeyDown(event: KeyboardEvent) {
      if (event.key !== 'Escape') {
        return
      }

      event.preventDefault()
      closeBoardDrawer()
    }

    document.addEventListener('keydown', handleBoardDrawerKeyDown)

    return () => {
      document.removeEventListener('keydown', handleBoardDrawerKeyDown)
    }
  }, [boardLifecycleAction, closeBoardDrawer, isCreateBoardModalOpen, isUpdatingBoardLifecycle, selectedBoard])

  function handleBoardSaved() {
    setIsCreateBoardModalOpen(false)
    setSelectedBoard(null)
    setSelectedBoardDetails(null)
    setBoardActionError('')
    setBoardActionMessage('Board created.')
    setIsBoardDetailsRefreshRequired(false)

    if (pageNumber !== 1) {
      boardListParamsRef.current = { pageNumber: 1, pageSize }
      setPageNumber(1)
      return
    }

    void reload()
  }

  function openBoardLifecycleConfirmation(action: BoardLifecycleAction, board: ProjectBoard | BoardDrawerDetails) {
    if (!canManageBoards || isBoardDetailsRefreshRequired || isRefreshingBoardDetails || isUpdatingBoardLifecycle) {
      return
    }

    setBoardActionError('')
    setBoardActionMessage('')
    setBoardDrawerErrors({})
    setBoardLifecycleAction(action)
    setBoardLifecycleTarget(board)
  }

  async function handleBoardLifecycleConfirm() {
    if (!projectId || !boardLifecycleAction || !boardLifecycleTarget || isBoardDetailsRefreshRequired || isUpdatingBoardLifecycle) {
      return
    }

    const action = boardLifecycleAction
    const targetBoard = boardLifecycleTarget
    const actionPastTense = getBoardLifecycleActionPastTense(action)
    setBoardActionError('')
    setBoardDrawerErrors({})
    setIsUpdatingBoardLifecycle(true)
    boardLifecycleRequestIdRef.current += 1
    const lifecycleRequestId = boardLifecycleRequestIdRef.current
    const lifecycleBoardId = targetBoard.id
    const lifecycleBoardListParams = boardListParamsRef.current
    boardLifecycleRequestRef.current = { boardId: lifecycleBoardId, requestId: lifecycleRequestId }
    const isCurrentLifecycleRequest = () =>
      boardLifecycleRequestRef.current?.boardId === lifecycleBoardId &&
      boardLifecycleRequestRef.current.requestId === lifecycleRequestId

    try {
      const targetBoardDetails = 'version' in targetBoard
        ? targetBoard
        : await getBoardDrawerDetails(projectId, lifecycleBoardId)

      if (!isCurrentLifecycleRequest()) {
        void reloadBoardListForParams(lifecycleBoardListParams)
        return
      }

      if (action === 'deactivate') {
        await deactivateBoard(projectId, lifecycleBoardId, targetBoardDetails.version)
      } else {
        await reactivateBoard(projectId, lifecycleBoardId, targetBoardDetails.version)
      }

      if (!isCurrentLifecycleRequest()) {
        void reloadBoardListForParams(lifecycleBoardListParams)
        return
      }

      setBoardLifecycleAction(null)
      setBoardLifecycleTarget(null)
      setBoardActionMessage(`Board ${actionPastTense}.`)
      setIsBoardDrawerEditing(false)

      if (selectedBoardDetailsRef.current?.id === lifecycleBoardId) {
        try {
          const refreshedBoard = await getBoardDrawerDetails(projectId, lifecycleBoardId)

          if (isCurrentLifecycleRequest() && selectedBoardDetailsRef.current?.id === lifecycleBoardId) {
            setSelectedBoardDetails(refreshedBoard)
            setBoardDrawerForm(getBoardDrawerFormState(refreshedBoard))
            setSelectedBoard(currentBoard => currentBoard
              ? currentBoard.id === lifecycleBoardId
                ? {
                ...currentBoard,
                name: refreshedBoard.name,
                startDate: refreshedBoard.startDate,
                endDate: refreshedBoard.endDate,
                status: refreshedBoard.status,
                isActive: refreshedBoard.isActive,
              }
                : currentBoard
              : currentBoard)
            setIsBoardDetailsRefreshRequired(false)
          }
        } catch (error) {
          if (isCurrentLifecycleRequest() && selectedBoardDetailsRef.current?.id === lifecycleBoardId) {
            setIsBoardDetailsRefreshRequired(true)
            setBoardActionError(
              `Board ${actionPastTense}, but board details could not be refreshed. ${getReadableBoardMutationError(
                error,
                'Please refresh board details before making another change.',
              )}`,
            )
          }
        }
      }

      const didReloadBoards = await reloadBoardListForParams(lifecycleBoardListParams)

      if (didReloadBoards === false && isCurrentLifecycleRequest()) {
        setBoardActionError(currentError =>
          currentError ||
          `Board ${actionPastTense}, but the board list could not be refreshed. Please refresh the board list.`,
        )
      }
    } catch (error) {
      if (isCurrentLifecycleRequest()) {
        const errorMessage = getReadableBoardMutationError(error, `Unable to ${action} board. Please try again.`)
        setBoardActionError(errorMessage)
        const hasOpenLifecycleBoardDrawer = selectedBoardDetailsRef.current?.id === lifecycleBoardId
        if (isProjectStateRefreshRequiredBoardActionError(error)) {
          if (hasOpenLifecycleBoardDrawer) {
            preserveBoardDrawerOnPermissionLossRef.current = true
            setIsBoardDetailsRefreshRequired(true)
          }
          setBoardActionError(hasOpenLifecycleBoardDrawer
            ? errorMessage
            : `${errorMessage} Refreshing project details.`)
          void (hasOpenLifecycleBoardDrawer
            ? onProjectBackgroundRefresh?.()
            : onProjectRefresh?.())
        }
        if (isBoardDetailsRefreshRequiredError(error)) {
          if (hasOpenLifecycleBoardDrawer) {
            setIsBoardDetailsRefreshRequired(true)
            setBoardActionError(errorMessage)
          } else {
            setIsBoardDetailsRefreshRequired(false)
            setBoardActionError(`${errorMessage} Refreshing board list.`)
            const didReloadBoards = await reloadBoardListForParams(lifecycleBoardListParams)

            if (didReloadBoards === false && isCurrentLifecycleRequest()) {
              setBoardActionError(`${errorMessage} Please refresh the board list.`)
            }
          }
        }
        setBoardLifecycleAction(null)
        setBoardLifecycleTarget(null)
      }
    } finally {
      if (isCurrentLifecycleRequest()) {
        setIsUpdatingBoardLifecycle(false)
        boardLifecycleRequestRef.current = null
      }
    }
  }

  return (
    <section className="project-boards-section" id="project-boards-section" aria-labelledby="project-boards-title">
      <div className="projects-header">
        <div>
          <h2 id="project-boards-title">Boards</h2>
        </div>
      </div>

      {boardActionMessage && !selectedBoard ? (
        <p className="toast-notification board-action-notification" role="status">
          {boardActionMessage}
        </p>
      ) : null}

      {boardActionError && !selectedBoard ? (
        <p className="form-error board-action-error" role="alert">
          {boardActionError}
        </p>
      ) : null}

      {isLoading && !boardsPage ? (
        <LoadingState title="Loading boards" message="Getting the project board list." />
      ) : null}

      {!isLoading && error ? (
        <ErrorState
          title="Boards unavailable"
          message={error}
          onRetry={() => void reload()}
        />
      ) : null}

      {!isLoading && !error && boardsPage && !hasBoards ? (
        <EmptyState
          title="No boards yet"
          message="Boards created for this project will appear here."
        />
      ) : null}

      {!error && hasBoards ? (
        <ul className="project-board-list" aria-label="Project boards">
          {boards.map(board => (
            <li
              key={board.id}
              className={[
                'project-board-list-item',
                board.isActive ? 'is-active-board' : 'is-inactive-board',
              ].filter(Boolean).join(' ')}
            >
              <button
                type="button"
                className="board-summary-button"
                aria-pressed={selectedBoard?.id === board.id}
                disabled={loadingBoardId === board.id}
                onClick={() => void openBoardDrawer(board)}
              >
                <span className="board-icon-placeholder" aria-hidden="true">
                  <ProjectBoardsIcon />
                </span>
                <span className="board-summary-copy">
                  <strong className="board-name">{board.name}</strong>
                  <span className="board-meta-line">
                    <span className="member-meta-item board-meta-item">
                      <BoardStartDateIcon />
                      {formatScheduleDate(board.startDate)}
                    </span>
                    <span className="member-meta-item board-meta-item">
                      <BoardEndDateIcon />
                      {formatScheduleDate(board.endDate)}
                    </span>
                    {Number.isFinite(board.taskCount) ? (
                      <span className="member-meta-item board-meta-item">
                        <BoardTaskCountIcon />
                        {formatTaskCount(board.taskCount)}
                      </span>
                    ) : null}
                  </span>
                </span>
              </button>
              <div className="member-card-badges board-card-badges">
                {board.isActive ? (
                  <span className={getBoardStatusClassName(board)}>
                    {formatBoardStatus(board.status)}
                  </span>
                ) : null}
                <span className={`member-badge board-active-${board.isActive ? 'active' : 'inactive'}`}>
                  {board.isActive ? 'Active' : 'Inactive'}
                </span>
                {canManageBoards ? (
                  <span className="board-card-actions" aria-label={`${board.name} board status actions`}>
                    <button
                      type="button"
                      className={[
                        'project-side-action',
                        'board-card-status-action',
                        board.isActive ? 'project-side-action-warning' : 'project-side-action-success',
                      ].filter(Boolean).join(' ')}
                      disabled={loadingBoardId === board.id || isUpdatingBoardLifecycle}
                      aria-label={board.isActive ? 'Deactivate board' : 'Reactivate board'}
                      title={board.isActive ? 'Deactivate board' : 'Reactivate board'}
                      onClick={() => openBoardLifecycleConfirmation(board.isActive ? 'deactivate' : 'reactivate', board)}
                    >
                      {board.isActive ? <DeactivateProjectIcon /> : <ReactivateProjectIcon />}
                    </button>
                  </span>
                ) : null}
              </div>
            </li>
          ))}
        </ul>
      ) : null}

      {showsPagination && boardsPage ? (
        <nav className="pagination-controls" aria-label="Board pagination">
          <label className="pagination-page-size">
            Items per page
            <select
              value={pageSize}
              disabled={isLoading}
              onChange={(event) => {
                const nextPageSize = Number(event.target.value)
                boardListParamsRef.current = { pageNumber: 1, pageSize: nextPageSize }
                setPageSize(nextPageSize)
                setPageNumber(1)
              }}
            >
              {PROJECT_BOARDS_PAGE_SIZE_OPTIONS.map(option => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </label>
          <div className="pagination-page-controls">
            <button
              type="button"
              disabled={boardsPage.pageNumber <= 1 || isLoading}
              onClick={() => setPageNumber(currentPage => {
                const nextPage = Math.max(1, currentPage - 1)
                boardListParamsRef.current = { pageNumber: nextPage, pageSize }

                return nextPage
              })}
            >
              Previous
            </button>
            <span>{getBoardPaginationLabel(boardsPage)}</span>
            <button
              type="button"
              disabled={boardsPage.pageNumber >= boardsPage.totalPages || isLoading}
              onClick={() => setPageNumber(currentPage => {
                const nextPage = currentPage + 1
                boardListParamsRef.current = { pageNumber: nextPage, pageSize }

                return nextPage
              })}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}

      {isCreateBoardModalOpen ? (
        <BoardFormModal
          projectId={projectId ?? ''}
          onClose={closeBoardFormModal}
          onProjectRefresh={onProjectRefresh}
          onSaved={handleBoardSaved}
        />
      ) : null}

      {selectedBoard ? (
        <div className="project-drawer-backdrop" role="presentation">
          <aside
            className="project-details-drawer board-details-drawer"
            role="dialog"
            aria-modal="true"
            aria-labelledby="board-drawer-title"
            tabIndex={-1}
          >
            <div className="project-drawer-header">
              <div className="project-drawer-title-row">
                <span className="board-icon-placeholder project-drawer-icon" aria-hidden="true">
                  <ProjectBoardsIcon />
                </span>
                <h2 id="board-drawer-title">{selectedBoardDetails?.name ?? selectedBoard.name}</h2>
                {selectedBoardStatusSource?.isActive ? (
                  <span className={getBoardStatusClassName(selectedBoardStatusSource)}>
                    {formatBoardStatus(selectedBoardStatusSource.status)}
                  </span>
                ) : null}
                <button
                  type="button"
                  className="project-drawer-close"
                  aria-label="Close board details"
                  onClick={closeBoardDrawer}
                >
                  <svg
                    className="project-drawer-close-icon"
                    aria-hidden="true"
                    focusable="false"
                    viewBox="0 0 24 24"
                  >
                    <path d="M18 6 6 18" />
                    <path d="m6 6 12 12" />
                  </svg>
                </button>
              </div>
            </div>

            <div className="board-drawer-body">
              {selectedBoardDetails ? (
                <nav className="board-drawer-action-rail" aria-label="Board actions">
                  {isBoardDrawerEditing ? (
                    <>
                      <button
                        type="submit"
                        form="board-drawer-edit-form"
                        className="project-side-action board-rail-confirm-action"
                        aria-label="Confirm board changes"
                        title="Confirm board changes"
                        disabled={isSavingBoardDrawer || isBoardDetailsRefreshRequired || isRefreshingBoardDetails}
                      >
                        <ConfirmActionIcon />
                      </button>
                      <button
                        type="button"
                        className="project-side-action board-rail-cancel-action"
                        aria-label="Cancel board changes"
                        title="Cancel board changes"
                        disabled={isSavingBoardDrawer}
                        onClick={resetBoardDrawerForm}
                      >
                        <CancelActionIcon />
                      </button>
                    </>
                  ) : (
                    <>
                      <Link
                        className="project-side-action board-rail-open-action"
                        aria-label="Open board"
                        title="Open board"
                        to={`/projects/${projectId}/boards/${selectedBoard.id}`}
                      >
                        <ProjectBoardsIcon />
                      </Link>
                      {canManageBoards && selectedBoardDetails.isActive ? (
                        <>
                          <button
                            type="button"
                            className="project-side-action"
                            aria-label="Edit board"
                            title="Edit board"
                            disabled={isBoardDetailsRefreshRequired || isRefreshingBoardDetails}
                            onClick={() => {
                              setBoardActionError('')
                              setBoardActionMessage('')
                              setBoardDrawerErrors({})
                              setIsBoardDrawerEditing(true)
                            }}
                          >
                            <EditProjectIcon />
                          </button>
                          <button
                            type="button"
                            className="project-side-action project-side-action-warning"
                            aria-label="Deactivate board"
                            title="Deactivate board"
                            disabled={isBoardDetailsRefreshRequired || isRefreshingBoardDetails || isUpdatingBoardLifecycle}
                            onClick={() => openBoardLifecycleConfirmation('deactivate', selectedBoardDetails)}
                          >
                            <DeactivateProjectIcon />
                          </button>
                        </>
                      ) : null}
                      {canManageBoards && !selectedBoardDetails.isActive ? (
                        <button
                          type="button"
                          className="project-side-action project-side-action-success"
                          aria-label="Reactivate board"
                          title="Reactivate board"
                          disabled={isBoardDetailsRefreshRequired || isRefreshingBoardDetails || isUpdatingBoardLifecycle}
                          onClick={() => openBoardLifecycleConfirmation('reactivate', selectedBoardDetails)}
                        >
                          <ReactivateProjectIcon />
                        </button>
                      ) : null}
                    </>
                  )}
                  <span className="project-side-action-separator" aria-hidden="true" />
                  <ActivityHistoryAction resource={{ type: 'board', projectId: projectId ?? '', boardId: selectedBoard.id }} />
                </nav>
              ) : null}

              <div className="project-drawer-content">
              {loadingBoardId === selectedBoard.id && !selectedBoardDetails ? (
                <LoadingState title="Loading board" message="Getting board details." />
              ) : null}

              {boardActionMessage ? (
                <p className="toast-notification board-action-notification board-drawer-notification" role="status">
                  {boardActionMessage}
                </p>
              ) : null}

              {boardActionError ? (
                <div className="form-error board-action-error" role="alert">
                  <p>{boardActionError}</p>
                  {isBoardDetailsRefreshRequired ? (
                    <button
                      type="button"
                      className="board-details-refresh-button"
                      aria-label={isRefreshingBoardDetails ? 'Refreshing board details' : 'Refresh board details'}
                      title={isRefreshingBoardDetails ? 'Refreshing board details' : 'Refresh board details'}
                      disabled={isRefreshingBoardDetails}
                      onClick={() => void refreshBoardDrawerDetails()}
                    >
                      <RefreshBoardDetailsIcon />
                    </button>
                  ) : null}
                </div>
              ) : null}

              {selectedBoardDetails && !isBoardDrawerEditing ? (
                <>
                  <section className="project-drawer-card project-drawer-description-card">
                    <MarkdownRenderer value={selectedBoardDetails.description || 'No description provided.'} />
                  </section>

                  <dl
                    className="project-drawer-facts project-drawer-card board-drawer-facts"
                    aria-label="Board facts"
                  >
                    <div>
                      <dt>
                        <BoardStartDateIcon />
                        Start date
                      </dt>
                      <dd>{formatScheduleDate(selectedBoardDetails.startDate)}</dd>
                    </div>
                    <div>
                      <dt>
                        <BoardEndDateIcon />
                        End date
                      </dt>
                      <dd>{formatScheduleDate(selectedBoardDetails.endDate)}</dd>
                    </div>
                    {selectedBoardDetails.isActive ? (
                      <div>
                        <dt>Status</dt>
                        <dd>{formatBoardStatus(selectedBoardDetails.status)}</dd>
                      </div>
                    ) : null}
                    <div>
                      <dt>Active state</dt>
                      <dd>{selectedBoardDetails.isActive ? 'Active' : 'Inactive'}</dd>
                    </div>
                    {selectedBoardDetails.status?.toLowerCase() === 'finished' && selectedBoardDetails.finishedAt && (
                      <div>
                        <dt>Finished at</dt>
                        <dd>{new Date(selectedBoardDetails.finishedAt).toLocaleString()}</dd>
                      </div>
                    )}
                    <div>
                      <dt>Created at</dt>
                      <dd>{formatTimestampDate(selectedBoardDetails.createdAt)}</dd>
                    </div>
                    <div>
                      <dt>Last updated</dt>
                      <dd>{formatTimestampDate(selectedBoardDetails.updatedAt)}</dd>
                    </div>
                  </dl>
                </>
              ) : null}

              {selectedBoardDetails && boardDrawerForm && isBoardDrawerEditing ? (
                <form
                  id="board-drawer-edit-form"
                  className="board-drawer-form"
                  noValidate
                  onSubmit={handleBoardDrawerSave}
                >
                  {boardDrawerErrors.form ? (
                    <p className="form-error" role="alert">
                      {boardDrawerErrors.form}
                    </p>
                  ) : null}

                  <section className="project-drawer-card project-drawer-description-card board-drawer-edit-card" aria-label="Board editable details">
                    <label className="form-field">
                      Board name
                      <input
                        type="text"
                        value={boardDrawerForm.name}
                        maxLength={BOARD_NAME_MAX_LENGTH}
                        disabled={!canManageBoards || !selectedBoardDetails.isActive || !isBoardDrawerEditing || isSavingBoardDrawer}
                        aria-invalid={Boolean(boardDrawerErrors.name)}
                        onChange={(event) => {
                          setBoardDrawerForm(currentForm => currentForm
                            ? { ...currentForm, name: event.target.value }
                            : currentForm)
                          setBoardDrawerErrors(currentErrors => ({ ...currentErrors, name: undefined, form: undefined }))
                        }}
                      />
                    </label>
                    {boardDrawerErrors.name ? (
                      <p className="field-error">{boardDrawerErrors.name}</p>
                    ) : null}

                    <div className="form-field">
                      <label htmlFor="board-drawer-description">Board description</label>
                      <MarkdownEditor
                        id="board-drawer-description"
                        value={boardDrawerForm.description}
                        maxLength={BOARD_DESCRIPTION_MAX_LENGTH}
                        disabled={!canManageBoards || !selectedBoardDetails.isActive || !isBoardDrawerEditing || isSavingBoardDrawer}
                        aria-invalid={Boolean(boardDrawerErrors.description)}
                        onChange={(event) => {
                          setBoardDrawerForm(currentForm => currentForm
                            ? { ...currentForm, description: event.target.value }
                            : currentForm)
                          setBoardDrawerErrors(currentErrors => ({ ...currentErrors, description: undefined, form: undefined }))
                        }}
                      />
                    </div>
                    {boardDrawerErrors.description ? (
                      <p className="field-error">{boardDrawerErrors.description}</p>
                    ) : null}
                  </section>

                  <dl className="project-drawer-facts project-drawer-card board-drawer-facts board-drawer-edit-grid" aria-label="Board facts">
                    <div>
                      <label className="form-field">
                        <span>
                          <BoardStartDateIcon />
                          Start date
                        </span>
                        <input
                          type="date"
                          value={boardDrawerForm.startDate}
                          min={boardDrawerStartDateMinimumValue}
                          disabled={!canManageBoards || !selectedBoardDetails.isActive || !isBoardDrawerEditing || isSavingBoardDrawer}
                          aria-invalid={Boolean(boardDrawerErrors.startDate)}
                          onChange={(event) => {
                            setBoardDrawerForm(currentForm => currentForm
                              ? { ...currentForm, startDate: event.target.value }
                              : currentForm)
                            setBoardDrawerErrors(currentErrors => ({
                              ...currentErrors,
                              startDate: undefined,
                              endDate: undefined,
                              form: undefined,
                            }))
                          }}
                        />
                      </label>
                      {boardDrawerErrors.startDate ? (
                        <p className="field-error">{boardDrawerErrors.startDate}</p>
                      ) : null}
                    </div>
                    <div>
                      <label className="form-field">
                        <span>
                          <BoardEndDateIcon />
                          End date
                        </span>
                        <input
                          type="date"
                          value={boardDrawerForm.endDate}
                          min={boardDrawerEndDateMinimumValue}
                          disabled={!canManageBoards || !selectedBoardDetails.isActive || !isBoardDrawerEditing || isSavingBoardDrawer}
                          aria-invalid={Boolean(boardDrawerErrors.endDate)}
                          onChange={(event) => {
                            setBoardDrawerForm(currentForm => currentForm
                              ? { ...currentForm, endDate: event.target.value }
                              : currentForm)
                            setBoardDrawerErrors(currentErrors => ({
                              ...currentErrors,
                              startDate: undefined,
                              endDate: undefined,
                              form: undefined,
                            }))
                          }}
                        />
                      </label>
                      {boardDrawerErrors.endDate ? (
                        <p className="field-error">{boardDrawerErrors.endDate}</p>
                      ) : null}
                    </div>
                    {selectedBoardDetails.isActive ? (
                      <div>
                        <dt>Status</dt>
                        <dd>{formatBoardStatus(selectedBoardDetails.status)}</dd>
                      </div>
                    ) : null}
                    <div>
                      <dt>Active state</dt>
                      <dd>{selectedBoardDetails.isActive ? 'Active' : 'Inactive'}</dd>
                    </div>
                    {selectedBoardDetails.status?.toLowerCase() === 'finished' && selectedBoardDetails.finishedAt && (
                      <div>
                        <dt>Finished at</dt>
                        <dd>{new Date(selectedBoardDetails.finishedAt).toLocaleString()}</dd>
                      </div>
                    )}
                    <div>
                      <dt>Created at</dt>
                      <dd>{formatTimestampDate(selectedBoardDetails.createdAt)}</dd>
                    </div>
                    <div>
                      <dt>Last updated</dt>
                      <dd>{formatTimestampDate(selectedBoardDetails.updatedAt)}</dd>
                    </div>
                  </dl>

                </form>
              ) : null}
              </div>
            </div>
          </aside>
        </div>
      ) : null}

      {boardLifecycleAction && boardLifecycleTarget ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="board-lifecycle-confirmation-title"
            aria-describedby="board-lifecycle-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="board-lifecycle-confirmation-title">
              {getBoardLifecycleActionLabel(boardLifecycleAction)} board
            </h2>
            <p id="board-lifecycle-confirmation-message">
              {getBoardLifecycleActionLabel(boardLifecycleAction)} {boardLifecycleTarget.name}?
            </p>
            {boardActionError ? (
              <p className="profile-conflict-error" role="alert">
                {boardActionError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                className={boardLifecycleAction === 'deactivate' ? 'warning-button' : 'success-button'}
                disabled={isUpdatingBoardLifecycle}
                onClick={() => void handleBoardLifecycleConfirm()}
              >
                {isUpdatingBoardLifecycle
                  ? `${getBoardLifecycleActionLabel(boardLifecycleAction)}...`
                  : getBoardLifecycleActionLabel(boardLifecycleAction)}
              </button>
              <button
                type="button"
                className="cancel-button"
                disabled={isUpdatingBoardLifecycle}
                onClick={() => {
                  setBoardLifecycleAction(null)
                  setBoardLifecycleTarget(null)
                  setBoardActionError('')
                }}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </section>
  )
})

function TransferOwnerIcon({ className = 'project-side-action-icon' }: { className?: string }) {
  return (
    <svg
      className={className}
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M12 3 4 7v6c0 5 3.5 7.5 8 8 4.5-.5 8-3 8-8V7Z" />
      <path d="M9 13h6" />
      <path d="m12 10 3 3-3 3" />
    </svg>
  )
}

export function ProjectDetailsPage() {
  const { projectId } = useParams()
  const location = useLocation()
  const projectMembersSectionRef = useRef<ProjectMembersSectionHandle | null>(null)
  const projectBoardsSectionRef = useRef<ProjectBoardsSectionHandle | null>(null)
  const [project, setProject] = useState<ProjectDetails | null>(null)
  const [loadedProjectId, setLoadedProjectId] = useState<string | null>(null)
  const [loadError, setLoadError] = useState('')
  const [isLoading, setIsLoading] = useState(Boolean(projectId))
  const [toastMessage, setToastMessage] = useState(() => {
    const state = location.state as { toastMessage?: unknown } | null
    return typeof state?.toastMessage === 'string' ? state.toastMessage : ''
  })
  const [lifecycleAction, setLifecycleAction] = useState<LifecycleAction | null>(null)
  const [lifecycleError, setLifecycleError] = useState('')
  const [lifecycleConflictMessage, setLifecycleConflictMessage] = useState('')
  const [lifecycleRefreshError, setLifecycleRefreshError] = useState('')
  const [isUpdatingLifecycle, setIsUpdatingLifecycle] = useState(false)
  const [isRefreshingLifecycleConflict, setIsRefreshingLifecycleConflict] = useState(false)
  const [isTransferOwnerModalOpen, setIsTransferOwnerModalOpen] = useState(false)
  const [ownershipCandidatesPage, setOwnershipCandidatesPage] = useState<AvailableProjectUsersPage | null>(null)
  const [pendingOwner, setPendingOwner] = useState<AvailableProjectUser | null>(null)
  const [ownershipCandidatePageNumber, setOwnershipCandidatePageNumber] = useState(1)
  const [isLoadingOwnershipCandidates, setIsLoadingOwnershipCandidates] = useState(false)
  const [ownershipCandidateSearch, setOwnershipCandidateSearch] = useState('')
  const [ownershipError, setOwnershipError] = useState('')
  const [ownershipRefreshError, setOwnershipRefreshError] = useState('')
  const [isTransferringOwnership, setIsTransferringOwnership] = useState(false)
  const requestVersion = useRef(0)
  const ownershipCandidatesRequestVersion = useRef(0)
  const previousProjectId = useRef(projectId)
  const canViewMembers = project?.isOwner || (project?.isActive && project.isActiveMember)
  const canViewBoards = canViewMembers

  const loadProject = useCallback(async (options: LoadProjectOptions = {}) => {
    const preserveCurrentProject = options.preserveCurrentProject === true

    if (!projectId) {
      setProject(null)
      setLoadedProjectId(null)
      setLoadError('Project id is missing.')
      setIsLoading(false)
      return false
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    if (!preserveCurrentProject) {
      setProject(null)
      setLoadedProjectId(null)
      setIsLoading(true)
    }
    setLoadError('')

    try {
      const nextProject = await getProjectDetails(projectId)

      if (requestVersion.current === currentRequestVersion) {
        setProject(nextProject)
        setLoadedProjectId(projectId)
      }

      return requestVersion.current === currentRequestVersion
    } catch (error) {
      if (requestVersion.current === currentRequestVersion) {
        setProject(null)
        setLoadedProjectId(null)
        setLoadError(toReadableProjectDetailsError(error))
      }

      return false
    } finally {
      if (!preserveCurrentProject && requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [projectId])

  const refreshProjectState = useCallback(
    () => loadProject({ preserveCurrentProject: true }),
    [loadProject],
  )

  useEffect(() => {
    let isCurrent = true

    async function loadProjectAfterEffect() {
      await Promise.resolve()

      if (isCurrent) {
        await loadProject()
      }
    }

    void loadProjectAfterEffect()

    return () => {
      isCurrent = false
      requestVersion.current += 1
    }
  }, [loadProject])

  useEffect(() => {
    const didProjectChange = previousProjectId.current !== projectId
    previousProjectId.current = projectId

    if (!didProjectChange) {
      return
    }

    setLifecycleAction(null)
    setLifecycleError('')
    setLifecycleConflictMessage('')
    setLifecycleRefreshError('')
    setIsUpdatingLifecycle(false)
    setIsRefreshingLifecycleConflict(false)
    setIsTransferOwnerModalOpen(false)
    setOwnershipCandidatesPage(null)
    setPendingOwner(null)
    setOwnershipCandidatePageNumber(1)
    setOwnershipCandidateSearch('')
    setOwnershipError('')
    setOwnershipRefreshError('')
    setIsTransferringOwnership(false)
    setToastMessage('')
  }, [projectId])

  useEffect(() => {
    if (!toastMessage) {
      return
    }

    const toastTimer = window.setTimeout(() => {
      setToastMessage('')
    }, 4000)

    return () => window.clearTimeout(toastTimer)
  }, [toastMessage])

  async function handleLifecycleConfirm() {
    if (!projectId || !project || !project.isOwner || !lifecycleAction || isUpdatingLifecycle) {
      return
    }

    const requestedAction = lifecycleAction
    const currentLifecycleVersion = requestVersion.current
    setLifecycleError('')
    setLifecycleConflictMessage('')
    setLifecycleRefreshError('')
    setIsUpdatingLifecycle(true)

    try {
      if (requestedAction === 'deactivate') {
        await deactivateProject(projectId, project.version)
      } else {
        await reactivateProject(projectId, project.version)
      }
    } catch (error) {
      if (requestVersion.current === currentLifecycleVersion) {
        if (isConcurrencyProjectError(error)) {
          setLifecycleConflictMessage(toReadableLifecycleError(error))
        } else {
          setLifecycleError(toReadableLifecycleError(error))
        }
      }

      return
    } finally {
      if (requestVersion.current === currentLifecycleVersion) {
        setIsUpdatingLifecycle(false)
      }
    }

    if (requestVersion.current !== currentLifecycleVersion) {
      return
    }

    setToastMessage(
      requestedAction === 'deactivate' ? 'Project deactivated.' : 'Project reactivated.',
    )
    setLifecycleAction(null)

    const refreshVersion = requestVersion.current + 1
    requestVersion.current = refreshVersion

    try {
      const refreshedProject = await getProjectDetails(projectId)

      if (requestVersion.current === refreshVersion) {
        setProject(refreshedProject)
        setLoadedProjectId(projectId)
      }
    } catch (error) {
      if (requestVersion.current === refreshVersion) {
        setLifecycleRefreshError(toReadableProjectDetailsError(error))
      }
    }
  }

  async function handleLifecycleRefresh() {
    const refreshRequestVersion = requestVersion.current
    setLifecycleRefreshError('')
    const didReload = await loadProject()

    if (!didReload && requestVersion.current === refreshRequestVersion + 1) {
      setLifecycleRefreshError('Unable to refresh the latest project details. Please try again.')
    }
  }

  async function handleLifecycleConflictRefresh() {
    setIsRefreshingLifecycleConflict(true)
    const didReload = await loadProject()
    setIsRefreshingLifecycleConflict(false)

    if (didReload) {
      setLifecycleConflictMessage('')
      setLifecycleAction(null)
    }
  }

  function openLifecycleConfirmation(action: LifecycleAction) {
    setLifecycleError('')
    setLifecycleConflictMessage('')
    setLifecycleRefreshError('')
    setLifecycleAction(action)
  }

  async function handleOwnershipRefresh() {
    setOwnershipRefreshError('')
    const didReload = await loadProject()

    if (!didReload) {
      setOwnershipRefreshError('Unable to refresh the latest project details. Please try again.')
    }
  }

  async function loadOwnershipCandidates(pageNumber: number, search = ownershipCandidateSearch) {
    if (!projectId || !project?.isOwner) {
      return
    }

    const currentRequestVersion = ownershipCandidatesRequestVersion.current + 1
    ownershipCandidatesRequestVersion.current = currentRequestVersion
    setOwnershipError('')
    setIsLoadingOwnershipCandidates(true)

    try {
      const candidatesPage = await getProjectOwnerTransferCandidates(
        projectId,
        pageNumber,
        OWNERSHIP_CANDIDATE_PAGE_SIZE,
        search,
      )

      if (ownershipCandidatesRequestVersion.current === currentRequestVersion) {
        setOwnershipCandidatesPage(candidatesPage)
        setOwnershipCandidatePageNumber(candidatesPage.pageNumber)
      }
    } catch (error) {
      if (ownershipCandidatesRequestVersion.current === currentRequestVersion) {
        setOwnershipError(toReadableMemberTransferError(error))
      }
    } finally {
      if (ownershipCandidatesRequestVersion.current === currentRequestVersion) {
        setIsLoadingOwnershipCandidates(false)
      }
    }
  }

  async function openOwnershipTransferModal() {
    if (!projectId || !project?.isOwner || isLoadingOwnershipCandidates) {
      return
    }

    setIsTransferOwnerModalOpen(true)
    setOwnershipCandidatesPage(null)
    setPendingOwner(null)
    setOwnershipCandidatePageNumber(1)
    setOwnershipCandidateSearch('')
    setOwnershipError('')
    setOwnershipRefreshError('')

    await loadOwnershipCandidates(1, '')
  }

  function closeOwnershipTransferModal() {
    if (isTransferringOwnership) {
      return
    }

    setIsTransferOwnerModalOpen(false)
    setOwnershipCandidatesPage(null)
    setPendingOwner(null)
    setOwnershipCandidatePageNumber(1)
    setOwnershipCandidateSearch('')
    setOwnershipError('')
  }

  async function handleOwnershipTransferConfirm(newOwnerId: string) {
    if (
      !projectId ||
      !project?.isOwner ||
      !newOwnerId ||
      isTransferringOwnership
    ) {
      return
    }

    setOwnershipError('')
    setOwnershipRefreshError('')
    setIsTransferringOwnership(true)

    try {
      await transferProjectOwner(projectId, newOwnerId)
    } catch (error) {
      setOwnershipError(toReadableMemberTransferError(error))
      setIsTransferringOwnership(false)
      return
    }

    setToastMessage('Project owner updated.')
    setIsTransferOwnerModalOpen(false)
    setOwnershipCandidatesPage(null)
    setPendingOwner(null)
    setOwnershipCandidatePageNumber(1)
    setOwnershipCandidateSearch('')

    const refreshVersion = requestVersion.current + 1
    requestVersion.current = refreshVersion

    try {
      const refreshedProject = await getProjectDetails(projectId)

      if (requestVersion.current === refreshVersion) {
        setProject(refreshedProject)
        setLoadedProjectId(projectId)
      }
    } catch (error) {
      if (requestVersion.current === refreshVersion) {
        setOwnershipRefreshError(toReadableProjectDetailsError(error))
      }
    } finally {
      if (requestVersion.current === refreshVersion) {
        setIsTransferringOwnership(false)
      }
    }
  }

  function getProjectActionRail() {
    if (!project) {
      return null
    }

    const actions = []

    if (project.isOwner && project.isActive) {
      actions.push(
        <Link
          key="edit-project"
          className="project-side-action project-side-action-success"
          to={`/projects/${projectId}/edit`}
          aria-label="Edit project"
          title="Edit project"
        >
          <EditProjectIcon />
        </Link>,
      )
      actions.push(
        <button
          key="deactivate-project"
          type="button"
          className="project-side-action project-side-action-warning"
          aria-label="Deactivate project"
          title="Deactivate project"
          onClick={() => {
            openLifecycleConfirmation('deactivate')
          }}
        >
          <DeactivateProjectIcon />
        </button>,
      )
      actions.push(
        <button
          key="create-project-board"
          type="button"
          className="project-side-action project-side-action-success"
          aria-label="Create board"
          title="Create board"
          onClick={() => {
            projectBoardsSectionRef.current?.openCreateBoardModal()
          }}
        >
          <CreateBoardIcon />
        </button>,
      )
    }

    if (project.isOwner && !project.isActive) {
      actions.push(
        <button
          key="reactivate-project"
          type="button"
          className="project-side-action"
          aria-label="Reactivate project"
          title="Reactivate project"
          onClick={() => {
            openLifecycleConfirmation('reactivate')
          }}
        >
          <ReactivateProjectIcon />
        </button>,
      )
    }

    if (project.isOwner) {
      actions.push(
        <button
          key="transfer-project-owner"
          type="button"
          className="project-side-action"
          aria-label="Transfer ownership"
          title="Transfer ownership"
          onClick={() => {
            void openOwnershipTransferModal()
          }}
        >
          <TransferOwnerIcon />
        </button>,
      )
    }

    if (project.isOwner && project.isActive) {
      actions.push(
        <button
          key="add-project-member"
          type="button"
          className="project-side-action"
          aria-label="Add member"
          title="Add member"
          onClick={() => {
            projectMembersSectionRef.current?.openAddMemberModal()
          }}
        >
          <AddMemberIcon />
        </button>,
      )
    }



    if (actions.length > 0) {
      actions.push(
        <span
          key="project-page-navigation-separator"
          className="project-side-action-separator"
          aria-hidden="true"
        />,
      )
    }

    actions.push(
      <a
        key="go-to-project-overview"
        className="project-side-action project-side-action-page-nav"
        href="#project-details-top"
        aria-label="Go to project overview"
        title="Go to project overview"
      >
        <ProjectOverviewIcon />
      </a>,
    )

    if (canViewBoards) {
      actions.push(
        <a
          key="go-to-project-boards"
          className="project-side-action project-side-action-page-nav"
          href="#project-boards-section"
          aria-label="Go to board section"
          title="Go to board section"
        >
          <ProjectBoardsIcon />
        </a>,
      )
    }

    if (canViewMembers) {
      actions.push(
        <a
          key="go-to-project-members"
          className="project-side-action project-side-action-page-nav"
          href="#project-members-section"
          aria-label="Go to member section"
          title="Go to member section"
        >
          <ProjectMembersIcon />
        </a>,
      )
    }

    actions.push(
      <span
        key="project-back-action-separator"
        className="project-side-action-separator"
        aria-hidden="true"
      />,
    )

    actions.push(
      <ActivityHistoryAction key="history" resource={{ type: 'project', projectId: projectId ?? '' }} />,
    )

    actions.push(
      <span key="project-return-action-separator" className="project-side-action-separator" aria-hidden="true" />,
    )

    actions.push(
      <Link
        key="back-to-projects"
        className="project-side-action"
        to="/projects"
        aria-label="Back to projects"
        title="Back to projects"
      >
        <BackToProjectsIcon />
      </Link>,
    )

    return (
      <nav className="project-side-actions" aria-label="Project actions">
        {actions}
      </nav>
    )
  }

  const projectActionRail = getProjectActionRail()
  const hasProjectActionRail = Boolean(projectActionRail)
  const ownershipCandidates = ownershipCandidatesPage?.items ?? []
  const hasOwnershipCandidateSearch = Boolean(ownershipCandidateSearch.trim())
  const hasOwnershipCandidates = Boolean(ownershipCandidatesPage && ownershipCandidatesPage.totalCount > 0)
  const canSearchOwnershipCandidates = Boolean(ownershipCandidatesPage && (hasOwnershipCandidates || hasOwnershipCandidateSearch))
  const ownerTransferEmptyMessage = project?.isActive
    ? 'Add an active member before transferring ownership.'
    : 'No members with active user accounts are eligible for this inactive project.'
  const showInitialOwnershipCandidatesLoading = Boolean(
    isLoadingOwnershipCandidates && !ownershipCandidatesPage,
  )
  const showOwnershipCandidatePagination = Boolean(
    ownershipCandidatesPage && ownershipCandidatesPage.totalPages > 1,
  )

  return (
    <div className={project ? 'project-details-shell' : undefined}>
      <section
        className={project
          ? `page-panel projects-panel project-details-panel${hasProjectActionRail ? ' has-fixed-action-rail' : ''}`
          : 'page-panel projects-panel'}
        aria-labelledby={project ? 'project-details-title' : undefined}
      >
        {project ? (
          <div id="project-details-top" className="project-details-header-anchor">
            <p className="eyebrow">Project details</p>
            <h1 id="project-details-title">{project.name}</h1>
            <MarkdownRenderer className="intro project-description" value={project.description || 'No description provided.'} />
          </div>
        ) : null}

      {toastMessage ? (
        <p className="toast-notification" role="status">
          {toastMessage}
        </p>
      ) : null}

      {lifecycleRefreshError ? (
        <div className="state-panel state-panel-error">
          <p role="alert">
            Project updated. {lifecycleRefreshError}
          </p>
          <div className="state-actions">
            <button type="button" onClick={() => void handleLifecycleRefresh()}>
              Refresh project data
            </button>
          </div>
        </div>
      ) : null}

      {ownershipRefreshError ? (
        <div className="state-panel state-panel-error">
          <p role="alert">
            Project owner updated. {ownershipRefreshError}
          </p>
          <div className="state-actions">
            <button type="button" onClick={() => void handleOwnershipRefresh()}>
              Refresh project data
            </button>
          </div>
        </div>
      ) : null}

      {isLoading ? (
        <LoadingState
          title="Loading project"
          message="Getting the latest project details."
        />
      ) : null}

      {!isLoading && loadError ? (
        <ErrorState
          title="Project unavailable"
          message={loadError}
          onRetry={() => void loadProject()}
          action={(
            <Link className="button-link" to="/projects">
              Go back
            </Link>
          )}
        />
      ) : null}

      {!isLoading && !loadError && project ? (
        <>
          <div className="project-details-groups">
            <section id="project-overview-section" aria-label="Project status">
              <dl className="project-overview-details project-status-details">
                <div>
                  <dt>Status</dt>
                  <dd>{project.isActive ? 'Active' : 'Inactive'}</dd>
                </div>
                {!project.isActive ? (
                  <div>
                    <dt>Deactivated at</dt>
                    <dd>{formatTimestampDate(project.deactivatedAt)}</dd>
                  </div>
                ) : null}
              </dl>
            </section>

            <section aria-labelledby="project-lifecycle-title">
              <h2 id="project-lifecycle-title">Timeline</h2>
              <dl className="project-overview-details">
                <div>
                  <dt>Start date</dt>
                  <dd>{formatScheduleDate(project.startDate)}</dd>
                </div>
                <div>
                  <dt>End date</dt>
                  <dd>{formatScheduleDate(project.endDate)}</dd>
                </div>
                <div>
                  <dt>Created at</dt>
                  <dd>{formatTimestampDate(project.createdAt)}</dd>
                </div>
                <div>
                  <dt>Last updated</dt>
                  <dd>{formatTimestampDate(project.updatedAt)}</dd>
                </div>
              </dl>
            </section>

            <section aria-labelledby="project-ownership-title">
              <h2 id="project-ownership-title">Project Owner</h2>
              <dl className="project-overview-details">
                <div>
                  <dt>Owner</dt>
                  <dd>{getOwnerLabel(project)}</dd>
                </div>
                <div>
                  <dt>Owner email</dt>
                  <dd>{project.owner.email?.trim() || 'Not set'}</dd>
                </div>
              </dl>
            </section>

            {canViewBoards ? (
              <ProjectBoardsSection
                canManageBoards={project.isOwner && project.isActive}
                onProjectBackgroundRefresh={refreshProjectState}
                onProjectRefresh={loadProject}
                ref={projectBoardsSectionRef}
                key={loadedProjectId ?? 'pending-project-boards'}
                projectId={loadedProjectId ?? undefined}
              />
            ) : null}

            {canViewMembers ? (
              <ProjectMembersSection
                canManageMembers={project.isOwner && project.isActive}
                ref={projectMembersSectionRef}
                key={[
                  loadedProjectId ?? 'pending-project-members',
                  project.owner.userId,
                  project.isActive ? 'active' : 'inactive',
                  project.isActiveMember ? 'active-member' : 'inactive-member',
                ].join('-')}
                projectId={loadedProjectId ?? undefined}
              />
            ) : null}
          </div>
        </>
      ) : null}

      {lifecycleAction ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="project-lifecycle-confirmation-title"
            aria-describedby="project-lifecycle-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="project-lifecycle-confirmation-title">
              {lifecycleAction === 'deactivate'
                ? 'Deactivate project'
                : 'Reactivate project'}
            </h2>
            <p id="project-lifecycle-confirmation-message">
              {lifecycleAction === 'deactivate'
                ? 'Deactivate this project?'
                : 'Reactivate this project?'}
            </p>
            {lifecycleError ? (
              <p className="profile-conflict-error" role="alert">
                {lifecycleError}
              </p>
            ) : null}
            {lifecycleConflictMessage ? (
              <p className="profile-conflict-error" role="alert">
                {lifecycleConflictMessage}
              </p>
            ) : null}
            <div className="modal-actions">
              {lifecycleConflictMessage ? (
                <button
                  type="button"
                  disabled={isRefreshingLifecycleConflict}
                  onClick={() => void handleLifecycleConflictRefresh()}
                >
                  {isRefreshingLifecycleConflict ? 'Refreshing...' : 'Refresh project data'}
                </button>
              ) : (
                <button
                  type="button"
                  className={lifecycleAction === 'deactivate' ? 'warning-button' : 'success-button'}
                  disabled={isUpdatingLifecycle}
                  onClick={() => void handleLifecycleConfirm()}
                >
                  {isUpdatingLifecycle
                    ? 'Updating...'
                    : lifecycleAction === 'deactivate'
                      ? 'Deactivate'
                      : 'Reactivate'}
                </button>
              )}
              <button
                type="button"
                className="cancel-button"
                disabled={isUpdatingLifecycle}
                onClick={() => {
                  setLifecycleAction(null)
                  setLifecycleError('')
                  setLifecycleConflictMessage('')
                }}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {isTransferOwnerModalOpen ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="create-project-modal add-member-modal owner-transfer-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="project-owner-transfer-title"
          >
            <div className="modal-header">
              <div>
                <p className="eyebrow">Project ownership</p>
                <h2 id="project-owner-transfer-title">Transfer ownership</h2>
              </div>
            </div>

            {showInitialOwnershipCandidatesLoading ? (
              <LoadingState title="Loading members" message="Finding eligible owners." />
            ) : null}

            {!isLoadingOwnershipCandidates && !ownershipError && ownershipCandidatesPage && !hasOwnershipCandidateSearch && !hasOwnershipCandidates ? (
              <EmptyState
                title="No eligible members"
                message={ownerTransferEmptyMessage}
              />
            ) : null}

            {ownershipError ? (
              <p className="profile-conflict-error" role="alert">
                {ownershipError}
              </p>
            ) : null}

            {canSearchOwnershipCandidates ? (
              <form
                className="member-management-panel owner-transfer-panel"
                role="search"
                aria-label="Ownership candidate search"
                onSubmit={(event) => {
                  event.preventDefault()
                }}
              >
                <label className="form-field">
                  Find members
                  <input
                    type="search"
                    value={ownershipCandidateSearch}
                    placeholder="Name, username, or email"
                    disabled={isTransferringOwnership}
                    onChange={(event) => {
                      const nextSearch = event.target.value
                      setOwnershipCandidateSearch(nextSearch)
                      setPendingOwner(null)
                      void loadOwnershipCandidates(1, nextSearch)
                    }}
                  />
                </label>
              </form>
            ) : null}

            {ownershipCandidatesPage && hasOwnershipCandidateSearch && ownershipCandidates.length === 0 ? (
              <p className="member-action-hint">No eligible members match that search.</p>
            ) : null}

            {ownershipCandidates.length > 0 ? (
              <ul className="available-user-list owner-candidate-list" aria-label="Ownership candidates">
                {ownershipCandidates.map(member => {
                  const memberLabel = getMemberTransferLabel(member)

                  return (
                    <li
                      key={member.id}
                      className="available-user-list-item"
                    >
                      <div className="available-user-option">
                        <span>
                          <strong>{memberLabel}</strong>
                          <span>{member.email || member.id}</span>
                        </span>
                        <span className="owner-candidate-actions">
                          <button
                            type="button"
                            className="add-member-icon-button ownership-transfer-icon-button"
                            aria-label={`Transfer ownership to ${memberLabel}`}
                            title="Transfer ownership"
                            disabled={isTransferringOwnership}
                            onClick={() => {
                              setPendingOwner(member)
                              setOwnershipError('')
                            }}
                          >
                            <TransferOwnerIcon className="member-action-icon" />
                          </button>
                        </span>
                      </div>
                    </li>
                  )
                })}
              </ul>
            ) : null}

            {showOwnershipCandidatePagination && ownershipCandidatesPage ? (
              <nav className="pagination-controls owner-candidate-pagination" aria-label="Ownership candidate pagination">
                <div className="pagination-page-controls">
                  <button
                    type="button"
                    disabled={ownershipCandidatesPage.pageNumber <= 1 || isLoadingOwnershipCandidates}
                    onClick={() => {
                      void loadOwnershipCandidates(Math.max(1, ownershipCandidatePageNumber - 1))
                    }}
                  >
                    Previous
                  </button>
                  <span aria-live="polite">
                    Page {ownershipCandidatesPage.pageNumber} of {ownershipCandidatesPage.totalPages} - {ownershipCandidatesPage.totalCount} candidate{ownershipCandidatesPage.totalCount === 1 ? '' : 's'}
                  </span>
                  <button
                    type="button"
                    disabled={ownershipCandidatesPage.pageNumber >= ownershipCandidatesPage.totalPages || isLoadingOwnershipCandidates}
                    onClick={() => {
                      void loadOwnershipCandidates(ownershipCandidatePageNumber + 1)
                    }}
                  >
                    Next
                  </button>
                </div>
              </nav>
            ) : null}

            <div className="modal-actions add-member-modal-actions">
              <button
                type="button"
                className="cancel-button"
                disabled={isTransferringOwnership}
                onClick={closeOwnershipTransferModal}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {pendingOwner ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="project-owner-transfer-confirmation-title"
            aria-describedby="project-owner-transfer-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="project-owner-transfer-confirmation-title">Transfer ownership</h2>
            <p
              id="project-owner-transfer-confirmation-message"
              className="ownership-transfer-confirmation-message"
            >
              Transfer <strong className="ownership-transfer-highlight"><OwnershipProjectTokenIcon />{project?.name ?? 'this project'}</strong> to <strong className="ownership-transfer-highlight"><OwnershipPersonTokenIcon />{getMemberTransferLabel(pendingOwner)}</strong>? Owner-only controls will move to this member. <strong className="ownership-transfer-highlight"><OwnershipPersonTokenIcon />{project ? getOwnerLabel(project) : 'The current owner'}</strong>{project?.isActive === false ? ' will be moved to inactive members because this project is inactive.' : ' will remain an active member unless this would exceed the active project limit.'}
            </p>
            {ownershipError ? (
              <p className="profile-conflict-error" role="alert">
                {ownershipError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                disabled={isTransferringOwnership}
                onClick={() => void handleOwnershipTransferConfirm(pendingOwner.id)}
              >
                {isTransferringOwnership ? 'Transferring...' : 'Transfer'}
              </button>
              <button
                type="button"
                className="cancel-button"
                disabled={isTransferringOwnership}
                onClick={() => {
                  setPendingOwner(null)
                  setOwnershipError('')
                }}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}
      </section>

      {projectActionRail}
    </div>
  )
}
