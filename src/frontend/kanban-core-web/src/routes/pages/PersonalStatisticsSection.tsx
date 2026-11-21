import { useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { LoadingIndicator } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { OWNED_PROJECTS_PATH, PROJECTS_PATH } from '../../projects/projectPaths'
import { DashboardSectionError } from './DashboardSectionError'
import { getPersonalStatistics } from './userDashboardApi'

const projectCards = [
  { count: 'totalProjects', label: 'Total Projects', to: PROJECTS_PATH },
  { count: 'ownedProjects', label: 'Owned Projects', to: OWNED_PROJECTS_PATH },
] as const

const taskCards = [
  { count: 'assignedTasks', label: 'Assigned Tasks', filter: 'all' },
  { count: 'completedTasks', label: 'Completed Tasks', filter: 'completed' },
] as const

function getStatisticsError(error: unknown) {
  return error instanceof ApiError && error.status === 403
    ? 'You do not have permission to view personal statistics.'
    : 'Unable to load personal statistics. Please try again.'
}

export function PersonalStatisticsSection({ onShowTasks }: {
  onShowTasks: (filter: 'all' | 'completed') => void
}) {
  const headingRef = useRef<HTMLHeadingElement>(null)
  const [retryError, setRetryError] = useState('')
  const { data, error, isLoading, reload } = useRequestQuery({
    load: getPersonalStatistics,
    getErrorMessage: getStatisticsError,
  })
  const failure = error || (isLoading ? retryError : '')

  return (
    <section className="state-panel user-dashboard-section" aria-labelledby="personal-statistics">
      <div className="loading-title-row">
        <h2 id="personal-statistics" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>
          Personal Statistics
        </h2>
        <LoadingIndicator active={isLoading} announce={!failure} label="Loading personal statistics" />
      </div>
      <div className="personal-statistics-content">
        {failure ? (
          <DashboardSectionError
            title="Personal statistics unavailable"
            message={failure}
            isRetrying={isLoading}
            headingRef={headingRef}
            onRetry={() => {
              setRetryError(error)
              void reload()
            }}
          />
        ) : null}
        {data || isLoading ? (
          <div className="personal-statistics-cards">
            {data ? (
              <>
                {projectCards.map(({ count, label, to }) => {
                  const formattedCount = data[count].toLocaleString()
                  return (
                    <Link key={count} className="dashboard-statistics-card" to={to} aria-label={`${label} ${formattedCount}`}>
                      <span>{label}</span>
                      <strong>{formattedCount}</strong>
                    </Link>
                  )
                })}
                {taskCards.map(({ count, label, filter }) => {
                  const formattedCount = data[count].toLocaleString()
                  return (
                    <button
                      key={count}
                      className="dashboard-statistics-card"
                      type="button"
                      aria-label={`${label} ${formattedCount}. Show ${filter} tasks in My Assigned Tasks`}
                      onClick={() => onShowTasks(filter)}
                    >
                      <span>{label}</span>
                      <strong>{formattedCount}</strong>
                    </button>
                  )
                })}
              </>
            ) : (
              <>
                {[...projectCards, ...taskCards].map(({ count, label }) => (
                  <div key={count} className="dashboard-statistics-card" aria-hidden="true">
                    <span>{label}</span>
                    <span className="dashboard-statistics-placeholder" />
                  </div>
                ))}
              </>
            )}
          </div>
        ) : null}
      </div>
    </section>
  )
}
