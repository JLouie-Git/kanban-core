import { useCallback, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { CreateProjectModal } from '../../components/CreateProjectModal'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import {
  getProjectDetails,
  getMyProjects,
  type ProjectDetails,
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

function formatProjectCardDate(value: string | null | undefined) {
  return value
    ? new Date(value).toLocaleDateString(undefined, {
        day: 'numeric',
        month: 'short',
        timeZone: 'UTC',
      })
    : 'Not set'
}

function pluralize(count: number, singular: string, plural = `${singular}s`) {
  return `${count} ${count === 1 ? singular : plural}`
}

function formatUpdatedDistance(value: string) {
  const updatedAt = new Date(value).getTime()
  const now = Date.now()

  if (!Number.isFinite(updatedAt)) {
    return 'recently'
  }

  const elapsedMs = Math.max(0, now - updatedAt)
  const elapsedMinutes = Math.floor(elapsedMs / 60000)

  if (elapsedMinutes < 1) {
    return 'just now'
  }

  if (elapsedMinutes < 60) {
    return `${elapsedMinutes}m ago`
  }

  const elapsedHours = Math.floor(elapsedMinutes / 60)
  if (elapsedHours < 24) {
    return `${elapsedHours}h ago`
  }

  const elapsedDays = Math.floor(elapsedHours / 24)
  if (elapsedDays < 30) {
    return `${elapsedDays}d ago`
  }

  return formatProjectCardDate(value)
}

function getProjectMetadata(project: ProjectOverview) {
  return [
    pluralize(project.boardCount, 'board'),
    pluralize(project.memberCount, 'member'),
    `Updated ${formatUpdatedDistance(project.updatedAt)}`,
  ].join(' • ')
}

export function ProjectsPage() {
  const { session } = useAuth()
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [expandedProjectId, setExpandedProjectId] = useState<string | null>(null)
  const [projectDetailsById, setProjectDetailsById] = useState<Record<string, ProjectDetails>>({})
  const [projectDetailsErrors, setProjectDetailsErrors] = useState<Record<string, string>>({})
  const [loadingProjectDetailsId, setLoadingProjectDetailsId] = useState<string | null>(null)
  const [isCreateProjectOpen, setIsCreateProjectOpen] = useState(false)

  const loadProjects = useCallback(async () => {
    if (!session) {
      throw new Error('Session is missing.')
    }

    return getMyProjects(pageNumber, pageSize)
  }, [pageNumber, pageSize, session])

  const {
    data: projectsPage,
    error: loadError,
    isLoading,
    reload: reloadProjects,
  } = useRequestQuery<ProjectPage>({
    clearDataOnLoad: true,
    enabled: Boolean(session),
    getErrorMessage: toReadableProjectsError,
    load: loadProjects,
  })

  function handlePageSizeChange(nextPageSize: number) {
    setPageSize(nextPageSize)
    setPageNumber(1)
    setExpandedProjectId(null)
  }

  async function loadInlineProjectDetails(projectId: string) {
    if (projectDetailsById[projectId] && !projectDetailsErrors[projectId]) {
      return
    }

    setLoadingProjectDetailsId(projectId)
    setProjectDetailsErrors(currentErrors => {
      const nextErrors = { ...currentErrors }
      delete nextErrors[projectId]

      return nextErrors
    })

    try {
      const details = await getProjectDetails(projectId)
      setProjectDetailsById(currentDetails => ({
        ...currentDetails,
        [projectId]: details,
      }))
    } catch (error) {
      setProjectDetailsErrors(currentErrors => ({
        ...currentErrors,
        [projectId]: toReadableProjectsError(error),
      }))
    } finally {
      setLoadingProjectDetailsId(currentProjectId =>
        currentProjectId === projectId ? null : currentProjectId,
      )
    }
  }

  async function toggleProject(projectId: string) {
    if (expandedProjectId === projectId) {
      setExpandedProjectId(null)
      return
    }

    setExpandedProjectId(projectId)
    await loadInlineProjectDetails(projectId)
  }

  const hasProjects = Boolean(projectsPage && projectsPage.totalCount > 0)
  const hasProjectsOnCurrentPage = Boolean(projectsPage && projectsPage.items.length > 0)
  const isEmptyWorkspace = Boolean(projectsPage && projectsPage.totalCount === 0)
  const isEmptyPage = Boolean(projectsPage && projectsPage.totalCount > 0 && projectsPage.items.length === 0)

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

        <div className="projects-header-actions pagination-aligned-actions">
          <button
            type="button"
            className="primary-action-button"
            onClick={() => setIsCreateProjectOpen(true)}
          >
            Create project
          </button>
        </div>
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
          onRetry={() => void reloadProjects()}
        />
      ) : null}

      {!isLoading && !loadError && isEmptyWorkspace ? (
        <EmptyState
          title="No projects yet"
          message="Projects you own or belong to will appear here."
        />
      ) : null}

      {!isLoading && !loadError && isEmptyPage ? (
        <EmptyState
          title="No projects on this page"
          message="This page is empty. Use pagination to return to a page with projects."
        />
      ) : null}

      {!isLoading && !loadError && projectsPage && hasProjectsOnCurrentPage ? (
        <div className="project-list" role="list" aria-label="Your projects">
          {[0, 1].map(columnIndex => (
            <div key={columnIndex} className="project-list-column" role="presentation">
              {projectsPage.items
                .map((project, projectIndex) => ({ project, projectIndex }))
                .filter(({ projectIndex }) => projectIndex % 2 === columnIndex)
                .map(({ project, projectIndex }) => {
            const isExpanded = expandedProjectId === project.id
            const shouldShowDetails = isExpanded || Boolean(projectDetailsById[project.id])
            const projectDetails = projectDetailsById[project.id]
            const projectDetailsError = projectDetailsErrors[project.id]
            const detailsId = `project-details-${project.id}`

            return (
              <div
                key={project.id}
                className="project-list-item"
                role="listitem"
                style={{ order: projectIndex }}
              >
                <button
                  type="button"
                  className="project-summary-button"
                  aria-expanded={isExpanded}
                  aria-controls={detailsId}
                  onClick={() => toggleProject(project.id)}
                >
                  <span className="project-card-main">
                    <span className="project-card-title-shell">
                      <span className="project-card-title">{project.name}</span>
                    </span>
                    <span className={project.isActive ? 'status-pill active' : 'status-pill'}>
                      {project.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </span>
                  <span className="project-card-description-preview">
                    {getProjectDescription(project)}
                  </span>
                  <span className="project-card-meta">
                    {getProjectMetadata(project)}
                  </span>
                </button>

                <div
                  className={[
                    'project-inline-details-shell',
                    isExpanded ? 'project-inline-details-shell-open' : '',
                  ].filter(Boolean).join(' ')}
                  id={detailsId}
                  aria-hidden={!isExpanded}
                >
                  <div className="project-inline-details">
                    {shouldShowDetails ? (
                      <>
                        <div className="project-expanded-summary">
                          <h2 className="project-expanded-title">{project.name}</h2>
                          <p className="project-expanded-description">
                            {projectDetails?.description?.trim() || getProjectDescription(project)}
                          </p>
                        </div>

                        {loadingProjectDetailsId === project.id ? (
                          <LoadingState
                            title="Loading project details"
                            message="Getting the project timeline."
                          />
                        ) : null}

                        {projectDetailsError ? (
                          <ErrorState
                            title="Project details unavailable"
                            message={projectDetailsError}
                            onRetry={() => void loadInlineProjectDetails(project.id)}
                          />
                        ) : null}

                        {projectDetails ? (
                          <dl>
                            <div>
                              <dt>Start date</dt>
                              <dd>{formatProjectCardDate(projectDetails.startDate)}</dd>
                            </div>
                            <div>
                              <dt>End date</dt>
                              <dd>{formatProjectCardDate(projectDetails.endDate)}</dd>
                            </div>
                            <div>
                              <dt>Created at</dt>
                              <dd>{formatProjectCardDate(projectDetails.createdAt)}</dd>
                            </div>
                            <div>
                              <dt>Updated at</dt>
                              <dd>{formatProjectCardDate(projectDetails.updatedAt)}</dd>
                            </div>
                            {projectDetails.deactivatedAt ? (
                              <div>
                                <dt>Deactivated at</dt>
                                <dd>{formatProjectCardDate(projectDetails.deactivatedAt)}</dd>
                              </div>
                            ) : null}
                          </dl>
                        ) : null}

                        <Link
                          className="button-link project-details-link"
                          to={`/projects/${project.id}`}
                          tabIndex={isExpanded ? undefined : -1}
                        >
                          Go to project
                        </Link>
                      </>
                    ) : null}
                  </div>
                </div>
              </div>
            )
          })}
            </div>
          ))}
        </div>
      ) : null}

      {!isLoading && !loadError && projectsPage && hasProjects ? (
        <nav className="pagination-controls project-pagination-controls" aria-label="Project pagination">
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
          <div className="pagination-page-controls">
            <button
              type="button"
              disabled={projectsPage.pageNumber <= 1 || isLoading}
              onClick={() => setPageNumber(currentPage => Math.max(1, currentPage - 1))}
            >
              Previous
            </button>
            <span aria-live="polite">{getPaginationLabel(projectsPage)}</span>
            <button
              type="button"
              disabled={projectsPage.pageNumber >= projectsPage.totalPages || isLoading}
              onClick={() => setPageNumber(currentPage => currentPage + 1)}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}

      {isCreateProjectOpen ? (
        <CreateProjectModal onClose={() => setIsCreateProjectOpen(false)} />
      ) : null}
    </section>
  )
}
