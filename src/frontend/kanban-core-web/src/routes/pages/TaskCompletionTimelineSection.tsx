import { TimelineSection } from './TimelineSection'
import { getTaskCompletionTimeline } from './userDashboardApi'

const labels = {
  title: 'Task Completion Timeline',
  history: 'Task completion timeline',
  data: 'task completion data',
  table: 'currently completed tasks',
  singularCount: 'completed task',
  countColumn: 'Completed tasks',
}

export function TaskCompletionTimelineSection() {
  return (
    <TimelineSection
      labels={labels}
      loadHistory={getTaskCompletionTimeline}
      description="Currently completed tasks assigned to you, grouped by completion date (UTC). Reopened, cancelled, rejected, and inactive tasks are excluded, as are tasks in inactive projects or boards. Reassigned tasks count toward their current assignee."
    />
  )
}
