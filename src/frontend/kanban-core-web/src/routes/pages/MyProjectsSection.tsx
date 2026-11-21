import { useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { CreateProjectModal } from '../../components/CreateProjectModal'
import { EmptyState, LoadingIndicator } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { PROJECTS_PATH } from '../../projects/projectPaths'
import { DashboardSectionError } from './DashboardSectionError'
import { getDashboardProjects } from './userDashboardApi'

const PROJECT_PREVIEW_LIMIT = 5
const projectColumns = ['Project', 'Owner', 'Status', 'Active boards', 'Active members']

function getProjectsError(error: unknown) {
  return error instanceof ApiError && error.status === 403
    ? 'You do not have permission to view your projects.'
    : 'Unable to load your projects. Please try again.'
}

export function MyProjectsSection() {
  const navigate = useNavigate()
  const { session, status } = useAuth()
  const headingRef = useRef<HTMLHeadingElement>(null)
  const createButtonRef = useRef<HTMLButtonElement>(null)
  const [isCreateOpen, setIsCreateOpen] = useState(false)
  const [retryError, setRetryError] = useState('')
  // Project creation has no role restriction in the existing authenticated workflow.
  const canCreateProject = status === 'authenticated' && Boolean(session)
  const { data, error, isLoading, reload } = useRequestQuery({
    enabled: canCreateProject,
    load: getDashboardProjects,
    getErrorMessage: getProjectsError,
  })
  const failure = error || (isLoading ? retryError : '')
  const projects = data?.slice(0, PROJECT_PREVIEW_LIMIT)

  return (
    <section className="state-panel user-dashboard-section my-projects-section" aria-labelledby="my-projects">
      <div className="my-projects-heading">
        <div className="loading-title-row">
          <h2 id="my-projects" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>My Projects</h2>
          <LoadingIndicator active={isLoading} announce={!failure} label="Loading your projects" />
        </div>
        <Link className="button-link my-projects-view-all" to={PROJECTS_PATH}>View all</Link>
      </div>
      {failure ? (
        <DashboardSectionError
          title="Projects unavailable"
          message={failure}
          isRetrying={isLoading}
          headingRef={headingRef}
          onRetry={() => {
            setRetryError(error)
            void reload()
          }}
        />
      ) : null}
      {(!data && (isLoading || failure)) || (projects && projects.length > 0) ? (
        <div className="my-projects-table">
          <table aria-label="Recently updated projects" aria-hidden={!data || undefined}>
            <thead>
              <tr>{projectColumns.map(column => <th key={column} scope="col">{column}</th>)}</tr>
            </thead>
            <tbody>
              {!data ? Array.from({ length: PROJECT_PREVIEW_LIMIT }, (_, index) => (
                <tr key={index}>
                  {projectColumns.map(column => <td key={column}><span className="assigned-tasks-placeholder" /></td>)}
                </tr>
              )) : projects?.map(project => {
                const owner = project.owner.displayName?.trim()
                  || project.owner.userName?.trim()
                  || project.owner.email?.trim()
                  || project.owner.userId
                const openProject = () => navigate(`${PROJECTS_PATH}/${project.projectId}`)

                return (
                  <tr
                    key={project.projectId}
                    className="my-project-row"
                    tabIndex={0}
                    aria-label={`Open project ${project.name}, ${project.isActive ? 'Active' : 'Inactive'}`}
                    onClick={() => void openProject()}
                    onKeyDown={event => {
                      if (event.key === 'Enter' || event.key === ' ') {
                        event.preventDefault()
                        void openProject()
                      }
                    }}
                  >
                    <td>
                      <span className="my-projects-name" title={project.name}>{project.name}</span>
                    </td>
                    <td title={owner}>{owner}</td>
                    <td>
                      <span className={project.isActive ? 'status-pill active' : 'status-pill'}>
                        {project.isActive ? 'Active' : 'Inactive'}
                      </span>
                    </td>
                    <td>{project.isActive && typeof project.activeBoardCount === 'number' ? project.activeBoardCount : '—'}</td>
                    <td>{project.isActive && typeof project.activeMemberCount === 'number' ? project.activeMemberCount : '—'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      ) : null}
      {projects?.length === 0 ? (
        <EmptyState
          title="No projects yet"
          message="Projects you own or have joined will appear here."
          action={canCreateProject ? (
            <button ref={createButtonRef} type="button" className="primary-action-button" onClick={() => setIsCreateOpen(true)}>
              Create Project
            </button>
          ) : null}
        />
      ) : null}
      {isCreateOpen && canCreateProject ? (
        <CreateProjectModal onClose={() => {
          setIsCreateOpen(false)
          createButtonRef.current?.focus()
        }} />
      ) : null}
    </section>
  )
}
