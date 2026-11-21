import { useRef, useState } from 'react'
import { AssignedTasksSection } from './AssignedTasksSection'
import { PersonalStatisticsSection } from './PersonalStatisticsSection'
import { MyProjectsSection } from './MyProjectsSection'
import { ProjectProgressSection } from './ProjectProgressSection'
import { TaskCompletionTimelineSection } from './TaskCompletionTimelineSection'
import type { AssignedTaskFilter } from './userDashboardApi'

export function UserDashboardPage() {
  const [taskOutcome, setTaskOutcome] = useState<AssignedTaskFilter>('unfinished')
  const assignedTasksHeadingRef = useRef<HTMLHeadingElement>(null)

  function showAssignedTasks(outcome: 'all' | 'completed') {
    setTaskOutcome(outcome)
    assignedTasksHeadingRef.current?.focus({ preventScroll: true })
    assignedTasksHeadingRef.current?.scrollIntoView()
  }

  return (
    <section className="page-panel user-dashboard" aria-labelledby="user-dashboard-title">
      <header>
        <h1 id="user-dashboard-title">User Dashboard</h1>
        <p className="intro">Review your projects, assigned tasks, and completion progress in one place.</p>
      </header>

      <div className="user-dashboard-sections">
        <PersonalStatisticsSection onShowTasks={showAssignedTasks} />
        <MyProjectsSection />
        <AssignedTasksSection
          headingRef={assignedTasksHeadingRef}
          outcome={taskOutcome}
          onOutcomeChange={setTaskOutcome}
        />
        <ProjectProgressSection />
        <TaskCompletionTimelineSection />
      </div>
    </section>
  )
}
