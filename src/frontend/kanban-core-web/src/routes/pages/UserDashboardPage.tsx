import { useRef, useState } from 'react'
import { AssignedTasksSection } from './AssignedTasksSection'
import { PersonalStatisticsSection } from './PersonalStatisticsSection'
import type { AssignedTaskFilter } from './userDashboardApi'

const upcomingSections = [
  { id: 'project-progress', title: 'Project Progress', description: 'Task outcomes for a selected project.' },
  { id: 'task-completion-timeline', title: 'Task Completion Timeline', description: 'Your completed tasks over time.' },
]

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
      </header>

      <div className="user-dashboard-sections">
        <PersonalStatisticsSection onShowTasks={showAssignedTasks} />
        <section className="state-panel user-dashboard-section" aria-labelledby="my-projects">
          <h2 id="my-projects">My Projects</h2>
          <p>Projects you own or have joined.</p>
        </section>
        <AssignedTasksSection
          headingRef={assignedTasksHeadingRef}
          outcome={taskOutcome}
          onOutcomeChange={setTaskOutcome}
        />
        {upcomingSections.map(({ id, title, description }) => (
          <section key={id} className="state-panel user-dashboard-section" aria-labelledby={id}>
            <h2 id={id}>{title}</h2>
            <p>{description}</p>
          </section>
        ))}
      </div>
    </section>
  )
}
