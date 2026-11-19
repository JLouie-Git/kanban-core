import { TimelineSection } from './TimelineSection'
import { getTaskCompletionTimeline } from './userDashboardApi'

const labels = {
  title: 'Task Completion Timeline',
  history: 'Task completion timeline',
  table: 'currently completed tasks',
  singularCount: 'completed task',
  countColumn: 'Completed tasks',
}

export function TaskCompletionTimelineSection() {
  return (
    <TimelineSection
      labels={labels}
      loadHistory={getTaskCompletionTimeline}
    />
  )
}
