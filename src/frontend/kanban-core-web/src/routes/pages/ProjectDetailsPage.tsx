import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import {
  deactivateProject,
  getProjectBoards,
  getProjectDetails,
  reactivateProject,
  transferProjectOwner,
  type ProjectBoard,
  type ProjectBoardsPage,
  type ProjectDetails,
} from '../../projects/projectsApi'
import {
  getProjectOwnerTransferCandidates,
  type AvailableProjectUser,
  type AvailableProjectUsersPage,
} from '../../projects/projectMembersApi'
import { ProjectMembersSection, type ProjectMembersSectionHandle } from '../../projects/ProjectMembersSection'
import { useRequestQuery } from '../../lib/requestState'

type LifecycleAction = 'deactivate' | 'reactivate'
const OWNERSHIP_CANDIDATE_PAGE_SIZE = 5
const PROJECT_BOARDS_PAGE_SIZE = 20
const PROJECT_BOARDS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const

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

function getBoardStatusClassName(board: ProjectBoard) {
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

function ProjectBoardsSection({ projectId }: { projectId?: string }) {
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(PROJECT_BOARDS_PAGE_SIZE)

  useEffect(() => {
    setPageNumber(1)
  }, [projectId])

  const loadBoards = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    return getProjectBoards(projectId, pageNumber, pageSize)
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

  return (
    <section className="project-boards-section" id="project-boards-section" aria-labelledby="project-boards-title">
      <div className="projects-header">
        <div>
          <h2 id="project-boards-title">Boards</h2>
        </div>
      </div>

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
        <>
          <EmptyState
            title="No boards yet"
            message="Boards created for this project will appear here."
          />
          <ul className="project-board-list project-board-placeholder-list" aria-label="Board layout preview">
            <li className="project-board-list-item project-board-placeholder-item" aria-disabled="true">
              <div className="board-summary-main">
                <span className="board-icon-placeholder" aria-hidden="true">
                  <ProjectBoardsIcon />
                </span>
                <span className="board-summary-copy">
                  <strong className="board-name">Sprint Planning Board</strong>
                  <span className="board-meta-line">
                    <span className="member-meta-item board-meta-item">
                      <BoardStartDateIcon />
                      Start Not set
                    </span>
                    <span className="member-meta-item board-meta-item">
                      <BoardEndDateIcon />
                      End Not set
                    </span>
                    <span className="member-meta-item board-meta-item">
                      <BoardTaskCountIcon />
                      {formatTaskCount(12)}
                    </span>
                  </span>
                </span>
              </div>
              <div className="member-card-badges board-card-badges">
                <span className="member-badge board-status-in-progress">
                  In Progress
                </span>
                <span className="member-badge board-active-active">
                  Active
                </span>
              </div>
            </li>
          </ul>
        </>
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
              <div className="board-summary-main">
                <span className="board-icon-placeholder" aria-hidden="true">
                  <ProjectBoardsIcon />
                </span>
                <span className="board-summary-copy">
                  <strong className="board-name">{board.name}</strong>
                  <span className="board-meta-line">
                    <span className="member-meta-item board-meta-item">
                      <BoardStartDateIcon />
                      Start {formatScheduleDate(board.startDate)}
                    </span>
                    <span className="member-meta-item board-meta-item">
                      <BoardEndDateIcon />
                      End {formatScheduleDate(board.endDate)}
                    </span>
                    {Number.isFinite(board.taskCount) ? (
                      <span className="member-meta-item board-meta-item">
                        <BoardTaskCountIcon />
                        {formatTaskCount(board.taskCount)}
                      </span>
                    ) : null}
                  </span>
                </span>
              </div>
              <div className="member-card-badges board-card-badges">
                <span className={getBoardStatusClassName(board)}>
                  {formatBoardStatus(board.status)}
                </span>
                <span className={`member-badge board-active-${board.isActive ? 'active' : 'inactive'}`}>
                  {board.isActive ? 'Active' : 'Inactive'}
                </span>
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
                setPageSize(Number(event.target.value))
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
              onClick={() => setPageNumber(currentPage => Math.max(1, currentPage - 1))}
            >
              Previous
            </button>
            <span>{getBoardPaginationLabel(boardsPage)}</span>
            <button
              type="button"
              disabled={boardsPage.pageNumber >= boardsPage.totalPages || isLoading}
              onClick={() => setPageNumber(currentPage => currentPage + 1)}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}
    </section>
  )
}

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

  const loadProject = useCallback(async () => {
    if (!projectId) {
      setProject(null)
      setLoadedProjectId(null)
      setLoadError('Project id is missing.')
      setIsLoading(false)
      return false
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    setProject(null)
    setLoadedProjectId(null)
    setIsLoading(true)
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
      if (requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [projectId])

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
          className="project-side-action"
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
          className="project-side-action project-side-action-danger"
          aria-label="Deactivate project"
          title="Deactivate project"
          onClick={() => {
            openLifecycleConfirmation('deactivate')
          }}
        >
          <DeactivateProjectIcon />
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
            <p className="intro project-description">
              {project.description?.trim() || 'No description provided.'}
            </p>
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
                key={[
                  loadedProjectId ?? 'pending-project-boards',
                  project.isActive ? 'active' : 'inactive',
                  project.isActiveMember ? 'active-member' : 'inactive-member',
                ].join('-')}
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
              <button
                type="button"
                className="secondary-button"
                disabled={isUpdatingLifecycle}
                onClick={() => {
                  setLifecycleAction(null)
                  setLifecycleError('')
                  setLifecycleConflictMessage('')
                }}
              >
                Cancel
              </button>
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
                  className={lifecycleAction === 'deactivate' ? 'danger-button' : undefined}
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
                className="secondary-button"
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
                className="secondary-button"
                disabled={isTransferringOwnership}
                onClick={() => {
                  setPendingOwner(null)
                  setOwnershipError('')
                }}
              >
                Cancel
              </button>
              <button
                type="button"
                disabled={isTransferringOwnership}
                onClick={() => void handleOwnershipTransferConfirm(pendingOwner.id)}
              >
                {isTransferringOwnership ? 'Transferring...' : 'Transfer'}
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
