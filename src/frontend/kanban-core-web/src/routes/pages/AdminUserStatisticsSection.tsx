import { getAdminUserStatistics, type AdminUserStatistics } from '../../admin/adminUsersApi'
import { AdminStatisticsSection, type AdminStatisticsCard } from './AdminStatisticsSection'

const userStatisticsCards = [
  { count: 'totalUsers', label: 'Total Users', to: '/administration/users' },
  { count: 'activeUsers', label: 'Active Users', to: '/administration/users?status=active' },
  { count: 'deactivatedUsers', label: 'Deactivated Users', to: '/administration/users?status=inactive' },
] as const satisfies readonly AdminStatisticsCard<keyof AdminUserStatistics>[]

export function AdminUserStatisticsSection() {
  return <AdminStatisticsSection subject="User" cards={userStatisticsCards} load={getAdminUserStatistics} />
}
