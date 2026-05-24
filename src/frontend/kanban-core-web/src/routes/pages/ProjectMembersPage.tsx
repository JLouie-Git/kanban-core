import { useCallback, useRef } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ProjectMembersSection, type ProjectMembersSectionHandle } from '../../projects/ProjectMembersSection'
import { getProjectDetails } from '../../projects/projectsApi'
import { useRequestQuery } from '../../lib/requestState'
import { ApiError } from '../../lib/api'

function toReadableProjectSummaryError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 404) {
      return 'This project could not be loaded.'
    }

    return error.message || 'Unable to load this project. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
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

export function ProjectMembersPage() {
  const { projectId } = useParams()
  const projectMembersSectionRef = useRef<ProjectMembersSectionHandle | null>(null)
  const loadProjectDetails = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    return getProjectDetails(projectId)
  }, [projectId])
  const {
    data: project,
    error: projectError,
    isLoading: isLoadingProject,
    reload: loadProject,
  } = useRequestQuery({
    enabled: Boolean(projectId),
    getErrorMessage: toReadableProjectSummaryError,
    load: loadProjectDetails,
  })

  const canManageMembers = Boolean(project?.isOwner && project.isActive)

  return (
    <div className={canManageMembers ? 'action-rail-shell' : undefined}>
      <section className={`page-panel projects-panel${canManageMembers ? ' has-fixed-action-rail' : ''}`}>
      <div>
        <p className="eyebrow">Project membership</p>
        <h1>Project members</h1>
      </div>

      {isLoadingProject ? (
        <LoadingState title="Loading project" message="Checking your project access." />
      ) : null}

      {!isLoadingProject && projectError ? (
        <ErrorState
          title="Project unavailable"
          message={projectError}
          onRetry={() => void loadProject()}
        />
      ) : null}

      {!isLoadingProject && !projectError ? (
        <ProjectMembersSection
          canManageMembers={canManageMembers}
          ref={projectMembersSectionRef}
          key={projectId ?? 'missing-project-members'}
          projectId={projectId}
          showIntro
        />
      ) : null}

      <div className="form-actions pagination-aligned-actions">
        <Link className="button-link secondary-button-link project-back-link" to={`/projects/${projectId ?? ''}`}>
          Back to project
        </Link>
      </div>
      </section>
      {canManageMembers ? (
        <nav className="project-side-actions" aria-label="Project member actions">
          <button
            type="button"
            className="project-side-action"
            aria-label="Add member"
            title="Add member"
            onClick={() => {
              projectMembersSectionRef.current?.openAddMemberModal()
            }}
          >
            <AddMemberIcon />
          </button>
        </nav>
      ) : null}
    </div>
  )
}
