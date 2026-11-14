import { getAdminProjectCreationHistory } from '../../admin/adminProjectsApi'
import { getAdminUserRegistrationHistory } from '../../admin/adminUsersApi'
import { AdminHistorySection } from './AdminHistorySection'
import { AdminProjectStatisticsSection } from './AdminProjectStatisticsSection'
import { AdminUserStatisticsSection } from './AdminUserStatisticsSection'

const registrationHistoryLabels = {
  title: 'User Registration History',
  history: 'Registration history',
  data: 'registration data',
  table: 'user registrations',
  singularCount: 'registration',
  countColumn: 'Registrations',
}

const projectHistoryLabels = {
  title: 'Project Creation History',
  history: 'Project creation history',
  data: 'project creation data',
  table: 'projects created',
  singularCount: 'project created',
  countColumn: 'Projects created',
}

export function AdminDashboardPage() {
  return (
    <section className="page-panel admin-page-panel" aria-labelledby="admin-dashboard-title">
      <header className="admin-page-header">
        <h1 id="admin-dashboard-title">Admin Dashboard</h1>
      </header>

      <div className="admin-dashboard-sections">
        <AdminUserStatisticsSection />
        <AdminProjectStatisticsSection />
        <AdminHistorySection labels={registrationHistoryLabels} loadHistory={getAdminUserRegistrationHistory} />
        <AdminHistorySection labels={projectHistoryLabels} loadHistory={getAdminProjectCreationHistory} />
      </div>
    </section>
  )
}
