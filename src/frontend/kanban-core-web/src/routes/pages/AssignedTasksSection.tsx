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
  const loadTasks = useCallback(async () => ({
    outcome,
    tasks: await getAssignedTaskPreview(outcome),
  }), [outcome])
  // Keep the error panel mounted during retry for the selection that failed.
  const [failedRequest, setFailedRequest] = useState<{ load: typeof loadTasks; message: string } | null>(null)
  const onError = useCallback((error: unknown) => {
    setFailedRequest({ load: loadTasks, message: getAssignedTasksError(error) })
  }, [loadTasks])
  const onSuccess = useCallback(() => setFailedRequest(null), [])
  const { data, isLoading, reload } = useRequestQuery({
    load: loadTasks,
    onError,
    onSuccess,
  })
  const tasks = data?.outcome === outcome ? data.tasks : null
  const failure = failedRequest?.load === loadTasks ? failedRequest.message : ''
  const showLoading = isLoading || (!tasks && !failure)

  return (
    <section className="state-panel user-dashboard-section assigned-tasks-section" aria-labelledby="my-assigned-tasks">
      <div className="assigned-tasks-heading">
        <h2 id="my-assigned-tasks" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>
          My Assigned Tasks
        </h2>
        <label className="dashboard-filter-field">
          <span>Task outcome</span>
          <select
            value={outcome}
            onChange={event => onOutcomeChange(event.target.value as AssignedTaskFilter)}
          >
            {Object.entries(outcomeOptions).map(([value, label]) => (
              <option value={value} key={value}>{label}</option>
            ))}
          </select>
        </label>
      </div>
      <div className="assigned-tasks-results">
        {failure ? (
          <DashboardSectionError
            title="Assigned tasks unavailable"
            message={failure}
            isRetrying={isLoading}
            headingRef={headingRef}
            onRetry={reload}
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
                    <td title={task.projectName}>{task.projectName}</td>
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
