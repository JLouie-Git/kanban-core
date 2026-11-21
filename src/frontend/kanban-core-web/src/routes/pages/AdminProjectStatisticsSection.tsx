import { getAdminProjectStatistics, type AdminProjectStatistics } from '../../admin/adminProjectsApi'
import { AdminStatisticsSection, type AdminStatisticsCard } from './AdminStatisticsSection'

const projectStatisticsCards = [
  { count: 'totalProjects', label: 'Total Projects', to: '/administration/projects' },
  { count: 'activeProjects', label: 'Active Projects', to: '/administration/projects?status=active' },
  { count: 'inactiveProjects', label: 'Inactive Projects', to: '/administration/projects?status=inactive' },
] as const satisfies readonly AdminStatisticsCard<keyof AdminProjectStatistics>[]

export function AdminProjectStatisticsSection() {
  return <AdminStatisticsSection subject="Project" cards={projectStatisticsCards} load={getAdminProjectStatistics} />
}
