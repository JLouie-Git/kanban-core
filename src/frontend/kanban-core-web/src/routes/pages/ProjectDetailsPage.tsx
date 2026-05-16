import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { getProjectDetails, type ProjectDetails } from '../../projects/projectsApi'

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

export function ProjectDetailsPage() {
  const { projectId } = useParams()
  const location = useLocation()
  const [project, setProject] = useState<ProjectDetails | null>(null)
  const [loadError, setLoadError] = useState('')
  const [isLoading, setIsLoading] = useState(Boolean(projectId))
  const [toastMessage, setToastMessage] = useState(() => {
    const state = location.state as { toastMessage?: unknown } | null
    return typeof state?.toastMessage === 'string' ? state.toastMessage : ''
  })
  const requestVersion = useRef(0)

  const loadProject = useCallback(async () => {
    if (!projectId) {
      setProject(null)
      setLoadError('Project id is missing.')
      setIsLoading(false)
      return
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    setProject(null)
    setIsLoading(true)
    setLoadError('')

    try {
      const nextProject = await getProjectDetails(projectId)

      if (requestVersion.current === currentRequestVersion) {
        setProject(nextProject)
      }
    } catch (error) {
      if (requestVersion.current === currentRequestVersion) {
        setProject(null)
        setLoadError(toReadableProjectDetailsError(error))
      }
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
    if (!toastMessage) {
      return
    }

    const toastTimer = window.setTimeout(() => {
      setToastMessage('')
    }, 4000)

    return () => window.clearTimeout(toastTimer)
  }, [toastMessage])

  return (
    <section
      className="page-panel projects-panel"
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
              <dl className="project-overview-details">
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
          </div>

          <div className="form-actions">
            {project.isOwner && project.isActive ? (
              <Link className="button-link" to={`/projects/${projectId}/edit`}>
                Edit project
              </Link>
            ) : null}
            <Link className="button-link secondary-button-link project-back-link" to="/projects">
              Back to projects
            </Link>
          </div>
        </>
      ) : null}
    </section>
  )
}
