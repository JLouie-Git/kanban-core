import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import {
  getMyProjects,
  type ProjectOverview,
  type ProjectPage,
} from '../../projects/projectsApi'

const PROJECTS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const

function toReadableProjectsError(error: unknown) {
  if (error instanceof ApiError) {
    return error.message || 'Unable to load your projects. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function getProjectDescription(project: ProjectOverview) {
  return project.description?.trim() || 'No description provided.'
}

function getPaginationLabel(projectsPage: ProjectPage) {
  if (projectsPage.totalCount === 0) {
    return 'No projects'
  }

  return `Page ${projectsPage.pageNumber} of ${projectsPage.totalPages} - ${projectsPage.totalCount} project${projectsPage.totalCount === 1 ? '' : 's'}`
}

export function ProjectsPage() {
  const { session, sessionGeneration } = useAuth()
  const [projectsPage, setProjectsPage] = useState<ProjectPage | null>(null)
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [loadError, setLoadError] = useState('')
  const [isLoading, setIsLoading] = useState(Boolean(session))
  const requestVersion = useRef(0)

  const loadProjects = useCallback(async () => {
    if (!session) {
      return
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    const currentSessionGeneration = sessionGeneration

    setIsLoading(true)
    setLoadError('')

    try {
      const nextProjectsPage = await getMyProjects(pageNumber, pageSize)

      if (
        requestVersion.current !== currentRequestVersion ||
        currentSessionGeneration !== sessionGeneration
      ) {
        return
      }

      setProjectsPage(nextProjectsPage)
    } catch (error) {
      if (requestVersion.current === currentRequestVersion) {
        setLoadError(toReadableProjectsError(error))
      }
    } finally {
      if (requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [pageNumber, pageSize, session, sessionGeneration])

  function handlePageSizeChange(nextPageSize: number) {
    setPageSize(nextPageSize)
    setPageNumber(1)
  }

  useEffect(() => {
    let isCurrent = true

    async function loadProjectsAfterEffect() {
      await Promise.resolve()

      if (isCurrent) {
        await loadProjects()
      }
    }

    void loadProjectsAfterEffect()

    return () => {
      isCurrent = false
      requestVersion.current += 1
    }
  }, [loadProjects])

  return (
    <section className="page-panel projects-panel" aria-labelledby="projects-title">
      <div className="projects-header">
        <div>
          <p className="eyebrow">Workspace projects</p>
          <h1 id="projects-title">Projects</h1>
          <p className="intro">
            Track the project spaces connected to your account.
          </p>
        </div>

        {projectsPage ? (
          <p className="projects-pagination-summary" aria-live="polite">
            {getPaginationLabel(projectsPage)}
          </p>
        ) : null}
      </div>

      {isLoading ? (
        <LoadingState
          title="Loading projects"
          message="Getting the projects you can access."
        />
      ) : null}

      {!isLoading && loadError ? (
        <ErrorState
          title="Projects unavailable"
          message={loadError}
          onRetry={() => void loadProjects()}
        />
      ) : null}

      {!isLoading && !loadError && projectsPage && projectsPage.items.length === 0 ? (
        <EmptyState
          title="No projects yet"
          message="Projects you own or belong to will appear here."
        />
      ) : null}

      {!isLoading && !loadError && projectsPage && projectsPage.items.length > 0 ? (
        <>
          <ul className="project-list" aria-label="Your projects">
            {projectsPage.items.map(project => (
              <li key={project.id} className="project-list-item">
                <div className="project-card-main">
                  <div>
                    <h2>{project.name}</h2>
                    <p>{getProjectDescription(project)}</p>
                  </div>
                  <span className={project.isActive ? 'status-pill active' : 'status-pill'}>
                    {project.isActive ? 'Active' : 'Inactive'}
                  </span>
                </div>

                <Link className="button-link project-details-link" to={`/projects/${project.id}`}>
                  View details
                </Link>
              </li>
            ))}
          </ul>

          <nav className="pagination-controls" aria-label="Project pagination">
            <label className="pagination-page-size">
              Items per page
              <select
                value={pageSize}
                disabled={isLoading}
                onChange={(event) => handlePageSizeChange(Number(event.target.value))}
              >
                {PROJECTS_PAGE_SIZE_OPTIONS.map(option => (
                  <option key={option} value={option}>
                    {option}
                  </option>
                ))}
              </select>
            </label>
            <button
              type="button"
              disabled={projectsPage.pageNumber <= 1 || isLoading}
              onClick={() => setPageNumber(currentPage => Math.max(1, currentPage - 1))}
            >
              Previous
            </button>
            <span>{getPaginationLabel(projectsPage)}</span>
            <button
              type="button"
              disabled={projectsPage.pageNumber >= projectsPage.totalPages || isLoading}
              onClick={() => setPageNumber(currentPage => currentPage + 1)}
            >
              Next
            </button>
          </nav>
        </>
      ) : null}
    </section>
  )
}
