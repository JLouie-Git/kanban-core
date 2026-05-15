import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { getProjectDetails, type ProjectDetails } from '../../projects/projectsApi'

function toReadableProjectDetailsError(error: unknown) {
  if (error instanceof ApiError) {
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

export function ProjectDetailsPage() {
  const { projectId } = useParams()
  const [project, setProject] = useState<ProjectDetails | null>(null)
  const [loadError, setLoadError] = useState('')
  const [isLoading, setIsLoading] = useState(Boolean(projectId))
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

  return (
    <section className="page-panel projects-panel" aria-labelledby="project-details-title">
      <div>
        <p className="eyebrow">Project details</p>
        <h1 id="project-details-title">{project?.name ?? 'Project'}</h1>
        <p className="intro">{project?.description?.trim() || 'Project overview details.'}</p>
      </div>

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
        />
      ) : null}

      {!isLoading && !loadError && project ? (
        <>
          <dl className="project-overview-details">
            <div>
              <dt>Status</dt>
              <dd>{project.isActive ? 'Active' : 'Inactive'}</dd>
            </div>
            <div>
              <dt>Start date</dt>
              <dd>{formatScheduleDate(project.startDate)}</dd>
            </div>
            <div>
              <dt>End date</dt>
              <dd>{formatScheduleDate(project.endDate)}</dd>
            </div>
            <div>
              <dt>Last updated</dt>
              <dd>{formatTimestampDate(project.updatedAt)}</dd>
            </div>
          </dl>

          <Link className="button-link project-back-link" to="/projects">
            Back to projects
          </Link>
        </>
      ) : null}
    </section>
  )
}
