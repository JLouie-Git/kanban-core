import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import {
  deactivateProject,
  getProjectDetails,
  reactivateProject,
  type ProjectDetails,
} from '../../projects/projectsApi'
import { ProjectMembersSection, type ProjectMembersSectionHandle } from '../../projects/ProjectMembersSection'

type LifecycleAction = 'deactivate' | 'reactivate'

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
  const requestVersion = useRef(0)
  const previousProjectId = useRef(projectId)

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

    if (project.isOwner && project.isActive) {
      actions.push(
        <span
          key="project-member-action-separator"
          className="project-side-action-separator"
          aria-hidden="true"
        />,
      )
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

    return (
      <nav className="project-side-actions" aria-label="Project actions">
        {actions}
      </nav>
    )
  }

  const projectActionRail = getProjectActionRail()
  const hasProjectActionRail = Boolean(projectActionRail)

  return (
    <div className={project ? 'project-details-shell' : undefined}>
      <section
        className={project
          ? `page-panel projects-panel project-details-panel${hasProjectActionRail ? ' has-fixed-action-rail' : ''}`
          : 'page-panel projects-panel'}
        aria-labelledby={project ? 'project-details-title' : undefined}
      >
        {project ? (
          <div>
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
            <section aria-label="Project status">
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

            {project.isActive ? (
              <ProjectMembersSection
                canManageMembers={project.isOwner}
                ref={projectMembersSectionRef}
                key={loadedProjectId ?? 'pending-project-members'}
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
      </section>

      {projectActionRail}
    </div>
  )
}
