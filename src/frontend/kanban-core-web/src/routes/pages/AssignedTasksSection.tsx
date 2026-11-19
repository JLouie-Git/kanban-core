import { useCallback, useState, type RefObject } from 'react'
import { useNavigate } from 'react-router-dom'
import { isTerminalOutcome } from '../../boards/statusOutcomes'
import { formatScheduleDate, getDueDateState } from '../../boards/taskDates'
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

const TASK_PREVIEW_LIMIT = 10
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
  const navigate = useNavigate()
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
  // Results are only valid for the outcome that produced them.
  const currentData = data?.outcome === outcome ? data : null
  const tasks = currentData?.tasks.slice(0, TASK_PREVIEW_LIMIT)
  const placeholderRowCount = Math.max(3, Math.min(data?.tasks.length ?? 0, TASK_PREVIEW_LIMIT))
  const failure = failedRequest?.load === loadTasks ? failedRequest.message : ''
  const showLoading = isLoading || (data?.outcome !== outcome && !failure)

  return (
    <section className="state-panel user-dashboard-section assigned-tasks-section" aria-labelledby="my-assigned-tasks">
      <div className="assigned-tasks-heading">
        <div className="assigned-tasks-title">
          <h2 id="my-assigned-tasks" className="dashboard-section-heading" ref={headingRef} tabIndex={-1}>
            My Assigned Tasks
          </h2>
          <span className="assigned-tasks-loading-slot" title={showLoading ? 'Loading assigned tasks' : undefined}>
            {showLoading ? <span className="state-spinner" aria-hidden="true" /> : null}
            {showLoading && !failure ? <span className="sr-only" role="status">Loading assigned tasks</span> : null}
          </span>
        </div>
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
        {!currentData || (tasks && tasks.length > 0) ? (
          <div className="assigned-tasks-table">
            <table aria-label="Assigned task preview" aria-hidden={!currentData || undefined}>
              <thead>
                <tr>{taskColumns.map(column => <th key={column} scope="col">{column}</th>)}</tr>
              </thead>
              <tbody>
                {!currentData ? Array.from({ length: placeholderRowCount }, (_, index) => (
                  <tr key={index}>
                    {taskColumns.map(column => (
                      <td key={column}><span className="assigned-tasks-placeholder" /></td>
                    ))}
                  </tr>
                )) : tasks?.map(task => {
                  const isOverdue = !isTerminalOutcome(task.outcome) && getDueDateState(task.dueDate) === 'Overdue'
                  const openTask = () => navigate(`/projects/${task.projectId}/boards/${task.boardId}?${new URLSearchParams({ taskId: task.taskId })}`)
                  return (
                    <tr
                      key={task.taskId}
                      className="assigned-task-row"
                      tabIndex={0}
                      aria-label={`View task ${task.title}`}
                      onClick={() => void openTask()}
                      onKeyDown={event => {
                        if (event.key === 'Enter' || event.key === ' ') {
                          event.preventDefault()
                          void openTask()
                        }
                      }}
                    >
                      <td>{task.title}</td>
                      <td title={task.projectName}>{task.projectName}</td>
                      <td>{task.boardName}</td>
                      <td>{task.statusName}</td>
                      <td>
                        <span className={isOverdue ? 'assigned-task-overdue' : undefined}>
                          {formatScheduleDate(task.dueDate)}
                          {isOverdue ? <span> (Overdue)</span> : null}
                        </span>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        ) : null}
        {tasks?.length === 0 ? <p role={!showLoading && !failure ? 'status' : undefined}>No assigned tasks match this filter.</p> : null}
      </div>
    </section>
  )
}
