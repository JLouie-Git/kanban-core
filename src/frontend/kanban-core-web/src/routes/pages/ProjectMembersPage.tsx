import { useCallback } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ProjectMembersSection } from '../../projects/ProjectMembersSection'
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

export function ProjectMembersPage() {
  const { projectId } = useParams()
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

  return (
    <section className="page-panel projects-panel">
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
          canManageMembers={Boolean(project?.isOwner && project.isActive)}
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
  )
}
