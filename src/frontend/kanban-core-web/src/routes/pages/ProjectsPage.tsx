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

function getProjectIconText(projectName: string) {
  const words = projectName
    .trim()
    .split(/\s+/)
    .filter(Boolean)

  if (words.length === 0) {
    return 'P'
  }

  return words
    .slice(0, 2)
    .map(word => word[0])
    .join('')
    .toUpperCase()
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
  const metadata = []

  if (typeof project.boardCount === 'number') {
    metadata.push(pluralize(project.boardCount, 'board'))
  }

  if (typeof project.memberCount === 'number') {
    metadata.push(pluralize(project.memberCount, 'member'))
  }

  if (project.updatedAt) {
    metadata.push(`Updated ${formatUpdatedDistance(project.updatedAt)}`)
  }

  return metadata.join(' • ')
}

export function ProjectsPage() {
  const { session } = useAuth()
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [selectedProjectId, setSelectedProjectId] = useState<string | null>(null)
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
    setSelectedProjectId(null)
  }

  async function loadProjectDetails(projectId: string) {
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

  async function selectProject(projectId: string) {
    setSelectedProjectId(projectId)
    await loadProjectDetails(projectId)
  }

  function closeProjectDrawer() {
    setSelectedProjectId(null)
  }

  const hasProjects = Boolean(projectsPage && projectsPage.totalCount > 0)
  const hasProjectsOnCurrentPage = Boolean(projectsPage && projectsPage.items.length > 0)
  const isEmptyWorkspace = Boolean(projectsPage && projectsPage.totalCount === 0)
  const isEmptyPage = Boolean(projectsPage && projectsPage.totalCount > 0 && projectsPage.items.length === 0)
  const selectedProject = projectsPage?.items.find(project => project.id === selectedProjectId) ?? null
  const selectedProjectDetails = selectedProjectId ? projectDetailsById[selectedProjectId] : null
  const selectedProjectDetailsError = selectedProjectId ? projectDetailsErrors[selectedProjectId] : null
  const isLoadingSelectedProjectDetails = Boolean(
    selectedProjectId && loadingProjectDetailsId === selectedProjectId,
  )
  const hasSelectedProjectCounts = Boolean(
    selectedProject &&
      (typeof selectedProject.boardCount === 'number' ||
        typeof selectedProject.memberCount === 'number'),
  )
  const shouldShowProjectDrawerFacts = hasSelectedProjectCounts || Boolean(selectedProjectDetails)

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
                  const isSelected = selectedProjectId === project.id
                  const metadata = getProjectMetadata(project)

                  return (
                    <div
                      key={project.id}
                      className="project-list-item"
                      role="listitem"
                      style={{ order: projectIndex }}
                    >
                      <button
                        type="button"
                        className={[
                          'project-summary-button',
                          isSelected ? 'project-summary-button-selected' : '',
                        ].filter(Boolean).join(' ')}
                        aria-pressed={isSelected}
                        onClick={() => void selectProject(project.id)}
                      >
                        <span className="project-card-main">
                          <span className="project-icon-placeholder" aria-hidden="true">
                            {getProjectIconText(project.name)}
                          </span>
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
                        {metadata ? (
                          <span className="project-card-meta">{metadata}</span>
                        ) : null}
                      </button>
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

      {selectedProject ? (
        <div
          className="project-drawer-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              closeProjectDrawer()
            }
          }}
        >
          <aside
            className="project-details-drawer"
            aria-labelledby="project-drawer-title"
            aria-modal="true"
            role="dialog"
          >
            <div className="project-drawer-header">
              <div className="project-drawer-title-row">
                <span className="project-icon-placeholder project-drawer-icon" aria-hidden="true">
                  {getProjectIconText(selectedProject.name)}
                </span>
                <h2 id="project-drawer-title">{selectedProject.name}</h2>
                <span className={selectedProject.isActive ? 'status-pill active' : 'status-pill'}>
                  {selectedProject.isActive ? 'Active' : 'Inactive'}
                </span>
                <button
                  type="button"
                  className="project-drawer-close"
                  aria-label="Close project details"
                  onClick={closeProjectDrawer}
                >
                  <svg
                    aria-hidden="true"
                    className="project-drawer-close-icon"
                    focusable="false"
                    viewBox="0 0 24 24"
                  >
                    <path d="M18 6 6 18" />
                    <path d="m6 6 12 12" />
                  </svg>
                </button>
              </div>
            </div>

            <div className="project-drawer-content">
              <section className="project-drawer-card project-drawer-description-card" aria-label="Project description">
                <p className="project-drawer-description">
                  {selectedProjectDetails?.description?.trim() || getProjectDescription(selectedProject)}
                </p>
              </section>

              {shouldShowProjectDrawerFacts ? (
                <dl className="project-drawer-facts project-drawer-card" aria-label="Project facts">
                  {typeof selectedProject.boardCount === 'number' ? (
                    <div>
                      <dt>Boards</dt>
                      <dd>{selectedProject.boardCount}</dd>
                    </div>
                  ) : null}
                  {typeof selectedProject.memberCount === 'number' ? (
                    <div>
                      <dt>Members</dt>
                      <dd>{selectedProject.memberCount}</dd>
                    </div>
                  ) : null}
                  {selectedProjectDetails ? (
                    <>
                      <div>
                        <dt>Start date</dt>
                        <dd>{formatProjectCardDate(selectedProjectDetails.startDate)}</dd>
                      </div>
                      <div>
                        <dt>End date</dt>
                        <dd>{formatProjectCardDate(selectedProjectDetails.endDate)}</dd>
                      </div>
                      <div>
                        <dt>Created at</dt>
                        <dd>{formatProjectCardDate(selectedProjectDetails.createdAt)}</dd>
                      </div>
                      <div>
                        <dt>Updated at</dt>
                        <dd>{formatProjectCardDate(selectedProjectDetails.updatedAt)}</dd>
                      </div>
                    </>
                  ) : null}
                </dl>
              ) : null}

              {isLoadingSelectedProjectDetails ? (
                <LoadingState
                  title="Loading project details"
                  message="Getting the project timeline."
                />
              ) : null}

              {selectedProjectDetailsError ? (
                <ErrorState
                  title="Project details unavailable"
                  message={selectedProjectDetailsError}
                  onRetry={() => {
                    if (selectedProjectId) {
                      void loadProjectDetails(selectedProjectId)
                    }
                  }}
                />
              ) : null}

              <Link
                className="button-link project-details-link project-drawer-action"
                to={`/projects/${selectedProject.id}`}
              >
                Go to project
              </Link>
            </div>
          </aside>
        </div>
      ) : null}

      {isCreateProjectOpen ? (
        <CreateProjectModal onClose={() => setIsCreateProjectOpen(false)} />
      ) : null}
    </section>
  )
}
