import { useCallback, useState, type RefObject } from 'react'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { DashboardSectionError } from './DashboardSectionError'
import { getAssignedTaskPreview, type AssignedTaskFilter } from './userDashboardApi'

const outcomeOptions = {
  unfinished: 'Unfinished',
  completed: 'Completed',
  cancelled: 'Cancelled',
  rejected: 'Rejected',
  all: 'All',
} satisfies Record<AssignedTaskFilter, string>

const taskColumns = ['Task', 'Project', 'Board', 'Status', 'Due date']

type AssignedTasksSectionProps = {
  headingRef: RefObject<HTMLHeadingElement | null>
  outcome: AssignedTaskFilter
  onOutcomeChange: (outcome: AssignedTaskFilter) => void
}

function getAssignedTasksError(error: unknown) {
  return error instanceof ApiError && error.status === 403
    ? 'You do not have permission to view assigned tasks.'
    : 'Unable to load assigned tasks. Please try again.'
}

export function AssignedTasksSection({ headingRef, outcome, onOutcomeChange }: AssignedTasksSectionProps) {
  const [retryError, setRetryError] = useState('')
  const loadTasks = useCallback(async () => ({
    outcome,
    tasks: await getAssignedTaskPreview(outcome),
  }), [outcome])
  const [failureOutcome, setFailureOutcome] = useState<AssignedTaskFilter | null>(null)
  const onError = useCallback(() => setFailureOutcome(outcome), [outcome])
  const { data, error, isLoading, reload } = useRequestQuery({
    load: loadTasks,
    getErrorMessage: getAssignedTasksError,
    onError,
  })
  const tasks = data?.outcome === outcome ? data.tasks : null
  const failure = failureOutcome === outcome ? error || (isLoading ? retryError : '') : ''
  const showLoading = isLoading || (!tasks && !failure)

  return (
    <section className="state-panel user-dashboard-section assigned-tasks-section" aria-labelledby="my-assigned-tasks">
      <h2 id="my-assigned-tasks" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>
        My Assigned Tasks
      </h2>
      <label className="pagination-page-size">
        Task outcome
        <select
          value={outcome}
          onChange={event => onOutcomeChange(event.target.value as AssignedTaskFilter)}
        >
          {Object.entries(outcomeOptions).map(([value, label]) => (
            <option value={value} key={value}>{label}</option>
          ))}
        </select>
      </label>
      <div className="assigned-tasks-results">
        {failure ? (
          <DashboardSectionError
            title="Assigned tasks unavailable"
            message={failure}
            isRetrying={isLoading}
            headingRef={headingRef}
            onRetry={() => {
              setRetryError(error)
              void reload()
            }}
          />
        ) : null}
        {showLoading || (!failure && tasks && tasks.length > 0) ? (
          <div className="assigned-tasks-table">
            {showLoading && !failure ? <span className="sr-only" role="status">Loading assigned tasks</span> : null}
            <table aria-label="Assigned task preview" aria-hidden={showLoading || undefined}>
              <thead>
                <tr>{taskColumns.map(column => <th key={column} scope="col">{column}</th>)}</tr>
              </thead>
              <tbody>
                {showLoading ? Array.from({ length: data?.tasks.length || 3 }, (_, index) => (
                  <tr key={index}>
                    {taskColumns.map(column => (
                      <td key={column}><span className="assigned-tasks-placeholder" /></td>
                    ))}
                  </tr>
                )) : tasks?.map(task => (
                  <tr key={task.taskId}>
                    <td>{task.title}</td>
                    <td>{task.projectName}</td>
                    <td>{task.boardName}</td>
                    <td>{task.statusName}</td>
                    <td>{new Date(task.dueDate).toLocaleDateString(undefined, { timeZone: 'UTC' })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
        {!showLoading && !failure && tasks?.length === 0 ? <p role="status">No assigned tasks match this filter.</p> : null}
      </div>
    </section>
  )
}
