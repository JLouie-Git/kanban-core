import { Link, useParams } from 'react-router-dom'
import { ProjectMembersSection } from '../../projects/ProjectMembersSection'

export function ProjectMembersPage() {
  const { projectId } = useParams()

  return (
    <section className="page-panel projects-panel">
      <div>
        <p className="eyebrow">Project membership</p>
        <h1>Project members</h1>
      </div>

      <ProjectMembersSection key={projectId ?? 'missing-project-members'} projectId={projectId} showIntro />

      <div className="form-actions pagination-aligned-actions">
        <Link className="button-link secondary-button-link project-back-link" to={`/projects/${projectId ?? ''}`}>
          Back to project
        </Link>
      </div>
    </section>
  )
}
