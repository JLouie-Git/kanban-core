import { EmptyState } from '../../components/StateComponents'
import { AdminProjectStatisticsSection } from './AdminProjectStatisticsSection'
import { AdminUserRegistrationHistorySection } from './AdminUserRegistrationHistorySection'
import { AdminUserStatisticsSection } from './AdminUserStatisticsSection'

export function AdminDashboardPage() {
  return (
    <section className="page-panel admin-page-panel" aria-labelledby="admin-dashboard-title">
      <header className="admin-page-header">
        <h1 id="admin-dashboard-title">Admin Dashboard</h1>
      </header>

      <div className="admin-dashboard-sections">
        <AdminUserStatisticsSection />
        <AdminProjectStatisticsSection />
        <AdminUserRegistrationHistorySection />
        <EmptyState title="Project Creation History" />
      </div>
    </section>
  )
}
