import { useState } from 'react'
import { useParams } from 'react-router-dom'

const adminStats = [
  { label: 'Users', value: '128', detail: '+12 this month' },
  { label: 'Active Projects', value: '34', detail: '7 updated today' },
  { label: 'Boards', value: '86', detail: 'Across active projects' },
  { label: 'Inactive Users', value: '9', detail: '2 pending review' },
]

const projectActivityTrends = {
  annual: [
    { label: '2022', value: 18 },
    { label: '2023', value: 28 },
    { label: '2024', value: 36 },
    { label: '2025', value: 48 },
    { label: '2026', value: 56 },
  ],
  quarterly: [
    { label: 'Q1', value: 24 },
    { label: 'Q2', value: 31 },
    { label: 'Q3', value: 39 },
    { label: 'Q4', value: 46 },
  ],
  monthly: [
    { label: 'Jan', value: 22 },
    { label: 'Feb', value: 27 },
    { label: 'Mar', value: 25 },
    { label: 'Apr', value: 34 },
    { label: 'May', value: 41 },
    { label: 'Jun', value: 45 },
  ],
  weekly: [
    { label: 'W1', value: 12 },
    { label: 'W2', value: 18 },
    { label: 'W3', value: 16 },
    { label: 'W4', value: 24 },
    { label: 'W5', value: 28 },
  ],
}

type ProjectActivityRange = keyof typeof projectActivityTrends

const projectActivityRangeLabels: Record<ProjectActivityRange, string> = {
  annual: 'Annual',
  quarterly: 'Quarterly',
  monthly: 'Monthly',
  weekly: 'Weekly',
}

const recentUsers = [
  { name: 'Ada Lovelace', email: 'ada@example.com', status: 'Active' },
  { name: 'Grace Hopper', email: 'grace@example.com', status: 'Active' },
  { name: 'Alan Turing', email: 'alan@example.com', status: 'Inactive' },
]

const deactivatedProjects = [
  { name: 'Legacy Migration', owner: 'Mina Patel', date: 'May 24' },
  { name: 'Archived Launch', owner: 'Owen Cruz', date: 'May 21' },
  { name: 'Old Support Queue', owner: 'Nia Brooks', date: 'May 18' },
]

const adminActions = [
  'Reactivated project Phoenix Rollout',
  'Transferred ownership for Billing Cleanup',
  'Deactivated inactive user account',
]

function getActivityPolyline(points: Array<{ value: number }>) {
  const width = 640
  const height = 210
  const padding = 20
  const maxValue = Math.max(...points.map((point) => point.value))
  const step = (width - padding * 2) / (points.length - 1)

  return points
    .map((point, index) => {
      const x = padding + index * step
      const y = height - padding - (point.value / maxValue) * (height - padding * 2)

      return `${x},${y}`
    })
    .join(' ')
}

export function AdminHomePage() {
  const [activityRange, setActivityRange] = useState<ProjectActivityRange>('monthly')
  const activityPoints = projectActivityTrends[activityRange]
  const activityPolyline = getActivityPolyline(activityPoints)
  const activityCoordinates = activityPolyline.split(' ')

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Admin overview</h1>
        <p className="intro">
          Manage users and projects from the dedicated administration area.
        </p>
      </div>

      <p className="admin-placeholder-note" role="note">
        Mock dashboard data for future admin screen development.
      </p>

      <div className="admin-stat-grid" aria-label="Admin summary metrics">
        {adminStats.map((stat) => (
          <article className="admin-stat-card" key={stat.label}>
            <span>{stat.label}</span>
            <strong>{stat.value}</strong>
            <p>{stat.detail}</p>
          </article>
        ))}
      </div>

      <section className="admin-chart-panel" aria-labelledby="project-activity-title">
        <div className="admin-chart-header">
          <div>
            <p className="eyebrow">Activity</p>
            <h2 id="project-activity-title">Project Activity Trend</h2>
          </div>

          <div className="admin-chart-range" aria-label="Project activity range">
            {(Object.keys(projectActivityRangeLabels) as ProjectActivityRange[]).map((range) => (
              <button
                type="button"
                key={range}
                className={activityRange === range ? 'is-active' : undefined}
                onClick={() => setActivityRange(range)}
                aria-pressed={activityRange === range}
              >
                {projectActivityRangeLabels[range]}
              </button>
            ))}
          </div>
        </div>

        <div className="admin-chart" aria-label="Mock project activity line chart">
          <svg viewBox="0 0 640 250" role="img" aria-labelledby="project-activity-chart-title">
            <title id="project-activity-chart-title">
              Mock {projectActivityRangeLabels[activityRange].toLowerCase()} project activity trend
            </title>
            <line x1="20" y1="210" x2="620" y2="210" />
            <line x1="20" y1="30" x2="20" y2="210" />
            <polyline points={activityPolyline} />
            {activityPoints.map((point, index) => {
              const [x, y] = activityCoordinates[index].split(',')

              return (
                <g key={point.label}>
                  <circle cx={x} cy={y} r="4" />
                  <text x={x} y="236">{point.label}</text>
                </g>
              )
            })}
          </svg>
        </div>
      </section>

      <div className="admin-secondary-grid">
        <section className="admin-dashboard-card" aria-labelledby="recent-users-title">
          <h2 id="recent-users-title">Recent Users</h2>
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Email</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {recentUsers.map((user) => (
                  <tr key={user.email}>
                    <td>{user.name}</td>
                    <td>{user.email}</td>
                    <td>{user.status}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>

        <section className="admin-dashboard-card" aria-labelledby="deactivated-projects-title">
          <h2 id="deactivated-projects-title">Recently Deactivated Projects</h2>
          <ul className="admin-activity-list">
            {deactivatedProjects.map((project) => (
              <li key={project.name}>
                <strong>{project.name}</strong>
                <span>{project.owner} - {project.date}</span>
              </li>
            ))}
          </ul>
        </section>

        <section className="admin-dashboard-card" aria-labelledby="latest-actions-title">
          <h2 id="latest-actions-title">Latest Admin Actions</h2>
          <ul className="admin-activity-list">
            {adminActions.map((action) => (
              <li key={action}>
                <strong>{action}</strong>
                <span>Placeholder audit entry</span>
              </li>
            ))}
          </ul>
        </section>
      </div>

    </section>
  )
}

export function AdminUsersPage() {
  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Users</h1>
        <p className="intro">
          User administration workflows will live here.
        </p>
      </div>
    </section>
  )
}

export function AdminProjectsPage() {
  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Projects</h1>
        <p className="intro">
          Project administration workflows will live here.
        </p>
      </div>
    </section>
  )
}

export function AdminProjectDetailsPage() {
  const { projectId } = useParams()

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Project details</h1>
        <p className="intro">
          Administrative project tools will be added for project {projectId}.
        </p>
      </div>
    </section>
  )
}
