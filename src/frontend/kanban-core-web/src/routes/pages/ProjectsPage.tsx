import { DrawerDetailsLink, DrawerReturnAction } from '../../components/DrawerActions'
import { MarkdownRenderer } from '../../components/MarkdownRenderer'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { CreateProjectModal } from '../../components/CreateProjectModal'
import { EmptyState, ErrorState, LoadingIndicator, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { useDebouncedValue } from '../../lib/useDebouncedValue'
import { OWNED_PROJECTS_FILTER, PROJECT_OWNERSHIP_PARAM, PROJECT_STATUS_PARAM } from '../../projects/projectPaths'
import {
  getProjectDetails,
  getMyProjects,
  type ProjectDetails,
  type ProjectOverview,
  type ProjectPage,
  type ProjectStatusFilter,
} from '../../projects/projectsApi'
import { DashboardSectionError } from './DashboardSectionError'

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
        year: 'numeric',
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

type ProjectMetadataIcon = 'boards' | 'members' | 'activity' | 'start' | 'end' | 'created'

type ProjectMetadataItem = {
  icon: ProjectMetadataIcon
  label: string
}

function getProjectMetadata(project: ProjectOverview) {
  const metadata: ProjectMetadataItem[] = []

  if (typeof project.boardCount === 'number') {
    metadata.push({
      icon: 'boards',
      label: pluralize(project.boardCount, 'board'),
    })
  }

  if (typeof project.memberCount === 'number') {
    metadata.push({
      icon: 'members',
      label: pluralize(project.memberCount, 'member'),
    })
  }

  if (project.updatedAt) {
    metadata.push({
      icon: 'activity',
      label: `Updated ${formatUpdatedDistance(project.updatedAt)}`,
    })
  }

  return metadata
}

function ProjectMetadataIcon({
  icon,
  className = 'project-card-meta-icon',
}: {
  icon: ProjectMetadataIcon
  className?: string
}) {
  if (icon === 'boards') {
    return (
      <svg aria-hidden="true" className={className} focusable="false" viewBox="0 0 24 24">
        <rect x="4" y="5" width="16" height="14" rx="2" />
        <path d="M8 9h8" />
        <path d="M8 13h5" />
      </svg>
    )
  }

  if (icon === 'members') {
    return (
      <svg aria-hidden="true" className={className} focusable="false" viewBox="0 0 24 24">
        <circle cx="9" cy="8" r="3" />
        <path d="M3.5 19a5.5 5.5 0 0 1 11 0" />
        <path d="M16 11a3 3 0 0 0 0-6" />
        <path d="M17.5 19a5.5 5.5 0 0 0-2.5-4.6" />
      </svg>
    )
  }

  if (icon === 'start' || icon === 'end') {
    return (
      <svg aria-hidden="true" className={className} focusable="false" viewBox="0 0 24 24">
        <path d="M5 4v16" />
        <path d="M5 5h12l-2 4 2 4H5" />
      </svg>
    )
  }

  if (icon === 'created') {
    return (
      <svg aria-hidden="true" className={className} focusable="false" viewBox="0 0 24 24">
        <path d="M12 5v14" />
        <path d="M5 12h14" />
        <circle cx="12" cy="12" r="8" />
      </svg>
    )
  }

  return (
    <svg aria-hidden="true" className={className} focusable="false" viewBox="0 0 24 24">
      <path d="M4 12h4l2-6 4 12 2-6h4" />
    </svg>
  )
}

function CreateProjectIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M12 5v14" />
      <path d="M5 12h14" />
    </svg>
  )
}

export function ProjectsPage() {
  const { session } = useAuth()
  const [searchParams, setSearchParams] = useSearchParams()
  const ownedByMe = searchParams.get(PROJECT_OWNERSHIP_PARAM) === OWNED_PROJECTS_FILTER
  const statusParam = searchParams.get(PROJECT_STATUS_PARAM)
  const status: ProjectStatusFilter = statusParam === 'active' || statusParam === 'inactive' ? statusParam : 'all'
  const search = searchParams.get('search') ?? ''
  const debouncedSearch = useDebouncedValue(search.trim())
  const filterKey = JSON.stringify([ownedByMe, status, search.trim()])
  const [previousFilterKey, setPreviousFilterKey] = useState(filterKey)
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [selectedProjectId, setSelectedProjectId] = useState<string | null>(null)
  const [projectDetailsById, setProjectDetailsById] = useState<Record<string, ProjectDetails>>({})
  const [projectDetailsErrors, setProjectDetailsErrors] = useState<Record<string, string>>({})
  const [loadingProjectDetailsId, setLoadingProjectDetailsId] = useState<string | null>(null)
  const [isCreateProjectOpen, setIsCreateProjectOpen] = useState(false)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const drawerRef = useRef<HTMLElement | null>(null)
  const previouslyFocusedElementRef = useRef<HTMLElement | null>(null)

  if (filterKey !== previousFilterKey) {
    setPreviousFilterKey(filterKey)
    setPageNumber(1)
    setSelectedProjectId(null)
  }

  const loadProjects = useCallback(async () => {
    if (!session) {
      throw new Error('Session is missing.')
    }

    const page = await getMyProjects(pageNumber, pageSize, ownedByMe, status, debouncedSearch)
    return { ownedByMe, status, search: debouncedSearch, pageNumber, pageSize, page }
  }, [ownedByMe, status, debouncedSearch, pageNumber, pageSize, session])

  const [failedRequest, setFailedRequest] = useState<{ load: typeof loadProjects; message: string } | null>(null)
  const handleLoadError = useCallback((error: unknown) => {
    setFailedRequest({ load: loadProjects, message: toReadableProjectsError(error) })
  }, [loadProjects])
  const clearLoadError = useCallback(() => setFailedRequest(null), [])
  const {
    data: result,
    isLoading: isRequestLoading,
    reload: reloadProjects,
  } = useRequestQuery({
    enabled: Boolean(session) && search.trim() === debouncedSearch,
    load: loadProjects,
    onError: handleLoadError,
    onSuccess: clearLoadError,
  })
  const projectsPage = result?.page
  const loadError = search.trim() === debouncedSearch && failedRequest?.load === loadProjects ? failedRequest.message : ''
  const isReplacingResults = result !== null && (
    result.ownedByMe !== ownedByMe || result.status !== status || result.search !== search.trim() ||
    result.pageNumber !== pageNumber || result.pageSize !== pageSize
  )
  const isLoading = isRequestLoading || search.trim() !== debouncedSearch || (!loadError && isReplacingResults)
  const showProjectPlaceholders = isReplacingResults && !loadError
  const showProjectResults = !isReplacingResults || showProjectPlaceholders
  const canGoToPreviousPage = Boolean(projectsPage && projectsPage.pageNumber > 1 && !isLoading && !loadError)
  const canGoToNextPage = Boolean(
    projectsPage && projectsPage.pageNumber < projectsPage.totalPages && !isLoading && !loadError,
  )

  const loadingMessage = ownedByMe ? 'Loading owned projects…' : 'Loading all projects…'
  const showLoadingMessage = isLoading && Boolean(projectsPage || loadError)

  function handleOwnershipChange(nextOwnedByMe: boolean) {
    const nextParams = new URLSearchParams(searchParams)
    if (nextOwnedByMe) {
      nextParams.set(PROJECT_OWNERSHIP_PARAM, OWNED_PROJECTS_FILTER)
    } else {
      nextParams.delete(PROJECT_OWNERSHIP_PARAM)
    }
    setSearchParams(nextParams)
  }

  function handlePageSizeChange(nextPageSize: number) {
    setPageSize(nextPageSize)
    setPageNumber(1)
    setSelectedProjectId(null)
  }

  function handleStatusChange(nextStatus: ProjectStatusFilter) {
    const nextParams = new URLSearchParams(searchParams)
    if (nextStatus === 'all') {
      nextParams.delete(PROJECT_STATUS_PARAM)
    } else {
      nextParams.set(PROJECT_STATUS_PARAM, nextStatus)
    }
    setSearchParams(nextParams)
  }

  function handleSearchChange(nextSearch: string) {
    const nextParams = new URLSearchParams(searchParams)
    if (nextSearch) {
      nextParams.set('search', nextSearch)
    } else {
      nextParams.delete('search')
    }
    setSearchParams(nextParams, { replace: true })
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

  async function selectProject(projectId: string, triggerElement?: HTMLElement) {
    if (isLoading) {
      return
    }

    previouslyFocusedElementRef.current =
      triggerElement ??
      (document.activeElement instanceof HTMLElement ? document.activeElement : null)
    setSelectedProjectId(projectId)
    await loadProjectDetails(projectId)
  }

  const closeProjectDrawer = useCallback(() => {
    setSelectedProjectId(null)
  }, [])

  const hasProjects = Boolean(projectsPage && projectsPage.totalCount > 0)
  const hasProjectsOnCurrentPage = Boolean(projectsPage && projectsPage.items.length > 0)
  const isEmptyWorkspace = Boolean(projectsPage && projectsPage.totalCount === 0)
  const isEmptyPage = Boolean(projectsPage && projectsPage.totalCount > 0 && projectsPage.items.length === 0)
  const hasSearchOrStatusFilter = status !== 'all' || Boolean(search.trim())
  const emptyTitle = result?.ownedByMe ? 'No owned projects' : 'No projects yet'
  const emptyMessage = result?.ownedByMe ? 'Projects you own will appear here.' : 'Projects you own or belong to will appear here.'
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

  useEffect(() => {
    if (!selectedProject) {
      return undefined
    }

    if (!previouslyFocusedElementRef.current) {
      previouslyFocusedElementRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null
    }

    const drawer = drawerRef.current
    const getFocusableElements = () => {
      if (!drawer) {
        return []
      }

      return Array.from(
        drawer.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), select:not([disabled]), textarea:not([disabled]), input:not([disabled]), [tabindex]:not([tabindex="-1"])',
        ),
      ).filter(element => !element.hasAttribute('disabled'))
    }

    const focusTimer = window.setTimeout(() => {
      const firstFocusableElement = getFocusableElements()[0]
      ;(firstFocusableElement ?? drawer)?.focus()
    }, 0)

    function handleDrawerKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault()
        closeProjectDrawer()
        return
      }

      if (event.key !== 'Tab') {
        return
      }

      const focusableElements = getFocusableElements()
      if (focusableElements.length === 0) {
        event.preventDefault()
        drawer?.focus()
        return
      }

      const firstElement = focusableElements[0]
      const lastElement = focusableElements[focusableElements.length - 1]

      if (event.shiftKey && document.activeElement === firstElement) {
        event.preventDefault()
        lastElement.focus()
        return
      }

      if (!event.shiftKey && document.activeElement === lastElement) {
        event.preventDefault()
        firstElement.focus()
      }
    }

    document.addEventListener('keydown', handleDrawerKeyDown)

    return () => {
      window.clearTimeout(focusTimer)
      document.removeEventListener('keydown', handleDrawerKeyDown)

      const previouslyFocusedElement = previouslyFocusedElementRef.current
      if (previouslyFocusedElement && document.contains(previouslyFocusedElement)) {
        previouslyFocusedElement.focus()
      }

      previouslyFocusedElementRef.current = null
    }
  }, [closeProjectDrawer, selectedProject])

  return (
    <div className="action-rail-shell">
      <section className="page-panel projects-panel has-fixed-action-rail" aria-labelledby="projects-title">
      <div className="projects-header">
        <div>
          <p className="eyebrow">Workspace projects</p>
          <div className="loading-title-row">
            <h1 id="projects-title" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>Projects</h1>
            <LoadingIndicator id="project-results-status" active={showLoadingMessage} label={loadingMessage} />
          </div>
          <p className="intro">
            Track the project spaces connected to your account.
          </p>
        </div>
      </div>

      <div className="admin-users-toolbar projects-filter-toolbar" aria-label="Project search and filters">
        <label className="admin-search-field" htmlFor="projects-search">
          <span>Search projects</span>
          <input id="projects-search" type="search" value={search} placeholder="Name, owner, or description"
            onChange={event => handleSearchChange(event.target.value)} />
        </label>
        <label className="admin-filter-field">
          <span>Status</span>
          <select value={status} onChange={event => handleStatusChange(event.target.value as ProjectStatusFilter)}>
            <option value="all">All projects</option>
            <option value="active">Active</option>
            <option value="inactive">Inactive</option>
          </select>
        </label>
        <label className="admin-filter-field">
          <span>Project ownership</span>
          <select
            value={ownedByMe ? OWNED_PROJECTS_FILTER : 'all'}
            onChange={event => handleOwnershipChange(event.target.value === OWNED_PROJECTS_FILTER)}
          >
            <option value="all">All projects</option>
            <option value={OWNED_PROJECTS_FILTER}>Owned projects</option>
          </select>
        </label>
      </div>

      {!projectsPage && isLoading && !loadError ? (
        <LoadingState
          title="Loading projects"
          message="Getting the projects you can access."
        />
      ) : null}

      {projectsPage && showProjectResults ? (
        <div
          className="project-results"
          data-placeholder={showProjectPlaceholders || undefined}
          aria-hidden={showProjectPlaceholders || undefined}
          inert={showProjectPlaceholders}
        >
          {isEmptyWorkspace ? (
            <EmptyState
              title={hasSearchOrStatusFilter ? 'No matching projects' : emptyTitle}
              message={hasSearchOrStatusFilter ? 'No projects match the selected search and filters.' : emptyMessage}
            />
          ) : null}

          {isEmptyPage ? (
            <EmptyState
              title="No projects on this page"
              message="This page is empty. Use pagination to return to a page with projects."
            />
          ) : null}

          {hasProjectsOnCurrentPage ? (
            <div className="project-list" role="list" aria-label="Your projects" aria-describedby="project-results-status">
              {projectsPage.items.map(project => {
                const isSelected = selectedProjectId === project.id
                const metadata = getProjectMetadata(project)

                return (
                  <div key={project.id} className="project-list-item" role="listitem">
                    <button
                      type="button"
                      className={[
                        'project-summary-button',
                        isSelected ? 'project-summary-button-selected' : '',
                      ].filter(Boolean).join(' ')}
                      aria-pressed={isSelected}
                      aria-disabled={isLoading || undefined}
                      onClick={(event) => void selectProject(project.id, event.currentTarget)}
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
                      {metadata.length > 0 ? (
                        <span className="project-card-meta">
                          {metadata.map((item) => (
                            <span key={item.icon} className="project-card-meta-item-shell">
                              <span className="project-card-meta-item">
                                <ProjectMetadataIcon icon={item.icon} />
                                <span>{item.label}</span>
                              </span>
                            </span>
                          ))}
                        </span>
                      ) : null}
                    </button>
                  </div>
                )
              })}
            </div>
          ) : null}
        </div>
      ) : null}

      {projectsPage && hasProjects ? (
        <nav className="pagination-controls project-pagination-controls" aria-label="Project pagination">
          <label className="pagination-page-size">
            Items per page
            <select
              value={pageSize}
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
              aria-disabled={!canGoToPreviousPage}
              onClick={() => {
                if (canGoToPreviousPage) setPageNumber(projectsPage.pageNumber - 1)
              }}
            >
              Previous
            </button>
            <span
              className="project-pagination-label"
              data-pending={isReplacingResults || undefined}
              aria-hidden={isReplacingResults || undefined}
              aria-live="polite"
            >
              {getPaginationLabel(projectsPage)}
            </span>
            <button
              type="button"
              aria-disabled={!canGoToNextPage}
              onClick={() => {
                if (canGoToNextPage) setPageNumber(projectsPage.pageNumber + 1)
              }}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}

      {loadError ? (
        <DashboardSectionError
          title="Projects unavailable"
          message={loadError}
          headingRef={headingRef}
          isRetrying={isLoading}
          onRetry={reloadProjects}
        />
      ) : null}

      {selectedProject ? (
        <div
          className="project-drawer-backdrop"
          role="presentation"
        >
          <aside
            ref={drawerRef}
            className="project-details-drawer board-details-drawer"
            aria-labelledby="project-drawer-title"
            aria-modal="true"
            role="dialog"
            tabIndex={-1}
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
              </div>
            </div>

            <div className="board-drawer-body">
              <nav className="board-drawer-action-rail" aria-label="Project drawer actions">
                <DrawerDetailsLink to={`/projects/${selectedProject.id}`} />
                <DrawerReturnAction label="Close project details" onReturn={closeProjectDrawer} />
              </nav>
              <div className="project-drawer-content">
                <section className="project-drawer-card project-drawer-description-card" aria-label="Project description">
                  <MarkdownRenderer className="project-drawer-description" value={selectedProjectDetails?.description || getProjectDescription(selectedProject)} />
                </section>

                {shouldShowProjectDrawerFacts ? (
                  <dl className="project-drawer-facts project-drawer-card" aria-label="Project facts">
                    {typeof selectedProject.boardCount === 'number' ? (
                      <div>
                        <dt>
                          <ProjectMetadataIcon icon="boards" className="project-drawer-fact-icon" />
                          <span>Boards</span>
                        </dt>
                        <dd>{selectedProject.boardCount}</dd>
                      </div>
                    ) : null}
                    {typeof selectedProject.memberCount === 'number' ? (
                      <div>
                        <dt>
                          <ProjectMetadataIcon icon="members" className="project-drawer-fact-icon" />
                          <span>Members</span>
                        </dt>
                        <dd>{selectedProject.memberCount}</dd>
                      </div>
                    ) : null}
                    {selectedProjectDetails ? (
                      <>
                        <div>
                          <dt>
                            <ProjectMetadataIcon icon="start" className="project-drawer-fact-icon" />
                            <span>Start date</span>
                          </dt>
                          <dd>{formatProjectCardDate(selectedProjectDetails.startDate)}</dd>
                        </div>
                        <div>
                          <dt>
                            <ProjectMetadataIcon icon="end" className="project-drawer-fact-icon" />
                            <span>End date</span>
                          </dt>
                          <dd>{formatProjectCardDate(selectedProjectDetails.endDate)}</dd>
                        </div>
                        <div>
                          <dt>
                            <ProjectMetadataIcon icon="created" className="project-drawer-fact-icon" />
                            <span>Created at</span>
                          </dt>
                          <dd>{formatProjectCardDate(selectedProjectDetails.createdAt)}</dd>
                        </div>
                        <div>
                          <dt>
                            <ProjectMetadataIcon icon="activity" className="project-drawer-fact-icon" />
                            <span>Updated at</span>
                          </dt>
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
              </div>
            </div>
          </aside>
        </div>
      ) : null}

      {isCreateProjectOpen ? (
        <CreateProjectModal onClose={() => setIsCreateProjectOpen(false)} />
      ) : null}
      </section>

      <nav className="project-side-actions" aria-label="Project list actions">
        <button
          type="button"
          className="project-side-action"
          aria-label="Create project"
          title="Create project"
          onClick={() => setIsCreateProjectOpen(true)}
        >
          <CreateProjectIcon />
        </button>
      </nav>
    </div>
  )
}
