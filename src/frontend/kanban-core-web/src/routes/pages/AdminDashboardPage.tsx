import { Link } from 'react-router-dom'
import { getAdminProjectCreationHistory } from '../../admin/adminProjectsApi'
import { getAdminUserRegistrationHistory } from '../../admin/adminUsersApi'
import { USER_DASHBOARD_PATH } from '../dashboardPaths'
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
      <header className="admin-page-header admin-dashboard-header">
        <p className="eyebrow">Administrator</p>
        <div className="dashboard-heading-row">
          <h1 id="admin-dashboard-title">Dashboard</h1>
          <Link className="button-link" to={USER_DASHBOARD_PATH}>User Dashboard</Link>
        </div>
        <p className="intro">Review user and project counts, registration trends, and project creation over time.</p>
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
