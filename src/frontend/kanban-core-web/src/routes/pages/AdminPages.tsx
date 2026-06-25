import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import {
  getAdminProject,
  getAdminProjectMembers,
  getAdminProjects,
  transferAdminProjectOwnership,
  type AdminProject,
  type AdminProjectMembersPageResult,
  type AdminProjectsPageResult,
  type AdminProjectStatusFilter,
} from '../../admin/adminProjectsApi'
import {
  deactivateAdminUser,
  getAdminUser,
  getAdminUserLookup,
  getAdminUsers,
  reactivateAdminUser,
  type AdminUser,
  type AdminUserLookup,
  type AdminUserLookupPageResult,
  type AdminUsersPageResult,
  type AdminUserStatusFilter,
} from '../../admin/adminUsersApi'
import { getSessionUserId } from '../../auth/roles'
import { useAuth } from '../../auth/useAuth'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useDebouncedValue } from '../../lib/useDebouncedValue'
import { useRequestQuery } from '../../lib/requestState'
import type { ProjectMemberStatusFilter } from '../../projects/projectMembersApi'

const adminStats = [
  { label: 'Users', value: '128', detail: '+12 this month' },
  { label: 'Active Projects', value: '34', detail: '7 updated today' },
  { label: 'Boards', value: '86', detail: 'Across active projects' },
  { label: 'Inactive Users', value: '9', detail: '2 pending review' },
]

const projectActivityTrends = {
  annual: [
    { label: '2022', value: 18 },
    { label: '2023', value: 28 },
    { label: '2024', value: 36 },
    { label: '2025', value: 48 },
    { label: '2026', value: 56 },
  ],
  quarterly: [
    { label: 'Q1', value: 24 },
    { label: 'Q2', value: 31 },
    { label: 'Q3', value: 39 },
    { label: 'Q4', value: 46 },
  ],
  monthly: [
    { label: 'Jan', value: 22 },
    { label: 'Feb', value: 27 },
    { label: 'Mar', value: 25 },
    { label: 'Apr', value: 34 },
    { label: 'May', value: 41 },
    { label: 'Jun', value: 45 },
  ],
  weekly: [
    { label: 'W1', value: 12 },
    { label: 'W2', value: 18 },
    { label: 'W3', value: 16 },
    { label: 'W4', value: 24 },
    { label: 'W5', value: 28 },
  ],
}

type ProjectActivityRange = keyof typeof projectActivityTrends
type UserStatusAction = 'deactivate' | 'reactivate'

const projectActivityRangeLabels: Record<ProjectActivityRange, string> = {
  annual: 'Annual',
  quarterly: 'Quarterly',
  monthly: 'Monthly',
  weekly: 'Weekly',
}

const recentUsers = [
  { name: 'Ada Lovelace', email: 'ada@example.com', status: 'Active' },
  { name: 'Grace Hopper', email: 'grace@example.com', status: 'Active' },
  { name: 'Alan Turing', email: 'alan@example.com', status: 'Inactive' },
]

const deactivatedProjects = [
  { name: 'Legacy Migration', owner: 'Mina Patel', date: 'May 24' },
  { name: 'Archived Launch', owner: 'Owen Cruz', date: 'May 21' },
  { name: 'Old Support Queue', owner: 'Nia Brooks', date: 'May 18' },
]

const adminActions = [
  'Reactivated project Phoenix Rollout',
  'Transferred ownership for Billing Cleanup',
  'Deactivated inactive user account',
]

const ADMIN_USERS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const
const ADMIN_PROJECTS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const
const ADMIN_PROJECT_MEMBERS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const
const ADMIN_OWNER_CANDIDATES_PAGE_SIZE = 10
const DEACTIVATE_ACTIVE_PROJECTS_CONFLICT = 'Cannot deactivate user because they own active projects.'
const DEACTIVATE_ACTIVE_PROJECTS_TRANSFER_PREFIX = 'Transfer ownership first for:'

function getPositiveIntegerSearchParam(searchParams: URLSearchParams, key: string, fallback: number) {
  const value = Number(searchParams.get(key))

  return Number.isInteger(value) && value > 0 ? value : fallback
}

function getAdminUserStatusSearchParam(searchParams: URLSearchParams): AdminUserStatusFilter {
  const value = searchParams.get('status')

  return value === 'active' || value === 'inactive' ? value : 'all'
}

function getAdminProjectStatusSearchParam(searchParams: URLSearchParams): AdminProjectStatusFilter {
  const value = searchParams.get('status')

  return value === 'active' || value === 'inactive' ? value : 'all'
}

function toReadableAdminUsersError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to manage users.'
    }

    if (error.status === 404) {
      return 'This user could not be loaded.'
    }

    return error.message || 'Unable to load users. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function toReadableAdminProjectsError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to review projects.'
    }

    if (error.status === 404) {
      return 'This project could not be loaded.'
    }

    if (error.status === 409) {
      return error.message || 'This project cannot be changed right now.'
    }

    return error.message || 'Unable to load projects. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function getDeactivateActiveProjectsConflict(message: string) {
  const trimmedMessage = message.trim()

  if (!trimmedMessage.startsWith(DEACTIVATE_ACTIVE_PROJECTS_CONFLICT)) {
    return null
  }

  const projectListIndex = trimmedMessage.indexOf(DEACTIVATE_ACTIVE_PROJECTS_TRANSFER_PREFIX)
  if (projectListIndex < 0) {
    return null
  }

  const rawProjectListWithWhitespace = trimmedMessage
    .slice(projectListIndex + DEACTIVATE_ACTIVE_PROJECTS_TRANSFER_PREFIX.length)
  const hasLineDelimitedProjectList = /\r?\n/.test(rawProjectListWithWhitespace)
  const rawProjectList = rawProjectListWithWhitespace
    .trim()

  const lineItems = rawProjectList
    .split(/\r?\n/)
    .map(projectName => projectName.trim())
    .filter(Boolean)

  const projectNames = hasLineDelimitedProjectList
    ? lineItems
    : rawProjectList
        .split(/,\s*/)
        .map(projectName => projectName.trim())
        .filter(Boolean)

  if (projectNames.length === 0) {
    return null
  }

  return {
    intro: DEACTIVATE_ACTIVE_PROJECTS_CONFLICT,
    instruction: DEACTIVATE_ACTIVE_PROJECTS_TRANSFER_PREFIX,
    projectNames,
  }
}

function getUserLabel(user: AdminUser) {
  return (
    user.displayName?.trim() ||
    user.userName?.trim() ||
    user.email?.trim() ||
    user.userId
  )
}

function getUserInitials(user: AdminUser) {
  const label = getUserLabel(user)
  const words = label
    .trim()
    .split(/\s+/)
    .filter(Boolean)

  if (words.length === 0) {
    return 'U'
  }

  return words
    .slice(0, 2)
    .map(word => word[0])
    .join('')
    .toUpperCase()
}

function getLookupUserLabel(user: AdminUserLookup) {
  return (
    user.displayName?.trim() ||
    user.email?.trim() ||
    user.id
  )
}

function getUserEmailPreview(email: string) {
  if (email.length <= 28) {
    return email
  }

  const [localPart, domain = ''] = email.split('@')
  const localPreview = localPart.length > 12 ? `${localPart.slice(0, 10)}...` : localPart
  const domainPreview = domain.length > 12 ? `...${domain.slice(-10)}` : domain

  return domain ? `${localPreview}@${domainPreview}` : `${email.slice(0, 24)}...`
}

function getOwnerLabel(project: AdminProject) {
  return (
    project.ownerDisplayName?.trim() ||
    project.ownerUserName?.trim() ||
    project.ownerEmail?.trim() ||
    project.ownerId
  )
}

function getMemberLabel(member: { displayName: string | null, userName: string | null, email: string | null, userId: string }) {
  return (
    member.displayName?.trim() ||
    member.userName?.trim() ||
    member.email?.trim() ||
    member.userId
  )
}

function getInitials(label: string) {
  const words = label
    .trim()
    .split(/\s+/)
    .filter(Boolean)

  if (words.length === 0) {
    return 'P'
  }

  return words
    .slice(0, 2)
    .map(word => word[0])
    .join('')
    .toUpperCase()
}

function formatAdminDate(value: string | null | undefined) {
  return value
    ? new Date(value).toLocaleDateString(undefined, {
        day: 'numeric',
        month: 'short',
        year: 'numeric',
      })
    : 'Not set'
}

function formatCountLabel(count: number, singular: string, plural = `${singular}s`) {
  return `${count} ${count === 1 ? singular : plural}`
}

function EmailIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M4 6h16v12H4z" />
      <path d="m4 7 8 6 8-6" />
    </svg>
  )
}

function CalendarIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M7 3v4" />
      <path d="M17 3v4" />
      <path d="M4 8h16" />
      <rect x="4" y="5" width="16" height="16" rx="2" />
    </svg>
  )
}

function OwnerIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8Z" />
      <path d="M4 21a8 8 0 0 1 16 0" />
      <path d="m8 3 2 2 2-3 2 3 2-2" />
    </svg>
  )
}

function DeactivateUserIcon() {
  return (
    <svg className="member-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="12" cy="12" r="9" />
      <path d="M8 12h8" />
    </svg>
  )
}

function ReactivateUserIcon() {
  return (
    <svg className="member-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M20 6v5h-5" />
      <path d="M4 18v-5h5" />
      <path d="M18.2 10A7 7 0 0 0 6.5 6.8L4 9" />
      <path d="M5.8 14A7 7 0 0 0 17.5 17.2L20 15" />
    </svg>
  )
}

function MembersIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="9" cy="8" r="3" />
      <path d="M3.5 19a5.5 5.5 0 0 1 11 0" />
      <circle cx="17" cy="10" r="2.5" />
      <path d="M15.5 16.5A4.5 4.5 0 0 1 21 19" />
    </svg>
  )
}

function ProjectsIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M4 6h7v6H4z" />
      <path d="M13 6h7v6h-7z" />
      <path d="M4 14h7v4H4z" />
      <path d="M13 14h7v4h-7z" />
    </svg>
  )
}

function OwnershipProjectTokenIcon() {
  return (
    <svg
      className="ownership-transfer-highlight-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <rect x="3" y="4" width="18" height="16" rx="2" />
      <path d="M8 8h8" />
      <path d="M8 12h5" />
      <path d="M8 16h7" />
    </svg>
  )
}

function OwnershipPersonTokenIcon() {
  return (
    <svg
      className="ownership-transfer-highlight-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <circle cx="12" cy="8" r="4" />
      <path d="M4 21a8 8 0 0 1 16 0" />
    </svg>
  )
}

function TransferOwnershipIcon() {
  return (
    <svg className="member-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M12 3 4 7v6c0 5 3.5 7.5 8 8 4.5-.5 8-3 8-8V7Z" />
      <path d="M9 13h6" />
      <path d="m12 10 3 3-3 3" />
    </svg>
  )
}

function CloseDrawerIcon() {
  return (
    <svg
      aria-hidden="true"
      className="project-drawer-close-icon"
      focusable="false"
      viewBox="0 0 24 24"
    >
      <path d="M18 6 6 18" />
      <path d="m6 6 12 12" />
    </svg>
  )
}

function BackToProjectsIcon() {
  return (
    <svg
      aria-hidden="true"
      className="project-side-action-icon"
      focusable="false"
      viewBox="0 0 24 24"
    >
      <path d="M19 12H5" />
      <path d="m12 19-7-7 7-7" />
    </svg>
  )
}

function getAdminUsersPaginationLabel(usersPage: AdminUsersPageResult) {
  if (usersPage.totalCount === 0) {
    return 'No users'
  }

  return `Page ${usersPage.pageNumber} of ${usersPage.totalPages} - ${usersPage.totalCount} user${usersPage.totalCount === 1 ? '' : 's'}`
}

function UserStatusPill({ isActive }: { isActive: boolean }) {
  return (
    <span className={isActive ? 'status-pill active' : 'status-pill'}>
      {isActive ? 'Active' : 'Inactive'}
    </span>
  )
}

function getActivityPolyline(points: Array<{ value: number }>) {
  const width = 640
  const height = 210
  const padding = 20
  const maxValue = Math.max(...points.map((point) => point.value))
  const step = (width - padding * 2) / (points.length - 1)

  return points
    .map((point, index) => {
      const x = padding + index * step
      const y = height - padding - (point.value / maxValue) * (height - padding * 2)

      return `${x},${y}`
    })
    .join(' ')
}

export function AdminHomePage() {
  const [activityRange, setActivityRange] = useState<ProjectActivityRange>('monthly')
  const activityPoints = projectActivityTrends[activityRange]
  const activityPolyline = getActivityPolyline(activityPoints)
  const activityCoordinates = activityPolyline.split(' ')

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Admin overview</h1>
        <p className="intro">
          Manage users and projects from the dedicated administration area.
        </p>
      </div>

      <p className="admin-placeholder-note" role="note">
        Mock dashboard data for future admin screen development.
      </p>

      <div className="admin-stat-grid" aria-label="Admin summary metrics">
        {adminStats.map((stat) => (
          <article className="admin-stat-card" key={stat.label}>
            <span>{stat.label}</span>
            <strong>{stat.value}</strong>
            <p>{stat.detail}</p>
          </article>
        ))}
      </div>

      <section className="admin-chart-panel" aria-labelledby="project-activity-title">
        <div className="admin-chart-header">
          <div>
            <p className="eyebrow">Activity</p>
            <h2 id="project-activity-title">Project Activity Trend</h2>
          </div>

          <div className="admin-chart-range" aria-label="Project activity range">
            {(Object.keys(projectActivityRangeLabels) as ProjectActivityRange[]).map((range) => (
              <button
                type="button"
                key={range}
                className={activityRange === range ? 'is-active' : undefined}
                onClick={() => setActivityRange(range)}
                aria-pressed={activityRange === range}
              >
                {projectActivityRangeLabels[range]}
              </button>
            ))}
          </div>
        </div>

        <div className="admin-chart" aria-label="Mock project activity line chart">
          <svg viewBox="0 0 640 250" role="img" aria-labelledby="project-activity-chart-title">
            <title id="project-activity-chart-title">
              Mock {projectActivityRangeLabels[activityRange].toLowerCase()} project activity trend
            </title>
            <line x1="20" y1="210" x2="620" y2="210" />
            <line x1="20" y1="30" x2="20" y2="210" />
            <polyline points={activityPolyline} />
            {activityPoints.map((point, index) => {
              const [x, y] = activityCoordinates[index].split(',')

              return (
                <g key={point.label}>
                  <circle cx={x} cy={y} r="4" />
                  <text x={x} y="236">{point.label}</text>
                </g>
              )
            })}
          </svg>
        </div>
      </section>

      <div className="admin-secondary-grid">
        <section className="admin-dashboard-card" aria-labelledby="recent-users-title">
          <h2 id="recent-users-title">Recent Users</h2>
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Email</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {recentUsers.map((user) => (
                  <tr key={user.email}>
                    <td>{user.name}</td>
                    <td>{user.email}</td>
                    <td>{user.status}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>

        <section className="admin-dashboard-card" aria-labelledby="deactivated-projects-title">
          <h2 id="deactivated-projects-title">Recently Deactivated Projects</h2>
          <ul className="admin-activity-list">
            {deactivatedProjects.map((project) => (
              <li key={project.name}>
                <strong>{project.name}</strong>
                <span>{project.owner} - {project.date}</span>
              </li>
            ))}
          </ul>
        </section>

        <section className="admin-dashboard-card" aria-labelledby="latest-actions-title">
          <h2 id="latest-actions-title">Latest Admin Actions</h2>
          <ul className="admin-activity-list">
            {adminActions.map((action) => (
              <li key={action}>
                <strong>{action}</strong>
                <span>Placeholder audit entry</span>
              </li>
            ))}
          </ul>
        </section>
      </div>

    </section>
  )
}

export function AdminUsersPage() {
  const { session } = useAuth()
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const userFilters = useMemo(() => ({
    pageNumber: getPositiveIntegerSearchParam(searchParams, 'page', 1),
    pageSize: getPositiveIntegerSearchParam(searchParams, 'pageSize', 20),
    search: searchParams.get('search') ?? '',
    selectedUserId: searchParams.get('userId'),
    statusFilter: getAdminUserStatusSearchParam(searchParams),
  }), [searchParams])
  const {
    pageNumber,
    pageSize,
    search,
    selectedUserId,
    statusFilter,
  } = userFilters
  const [selectedUserPreview, setSelectedUserPreview] = useState<AdminUser | null>(null)
  const [pendingAction, setPendingAction] = useState<{
    action: UserStatusAction
    user: AdminUser
  } | null>(null)
  const [actionError, setActionError] = useState('')
  const [toastMessage, setToastMessage] = useState('')
  const [isTableNotificationVisible, setIsTableNotificationVisible] = useState(false)
  const [isUpdatingUser, setIsUpdatingUser] = useState(false)
  const debouncedSearch = useDebouncedValue(search)
  const currentUserId = getSessionUserId(session)

  const updateUserFilters = useCallback((nextFilters: {
    pageNumber?: number
    pageSize?: number
    search?: string
    selectedUserId?: string | null
    statusFilter?: AdminUserStatusFilter
  }) => {
    const nextPageNumber = nextFilters.pageNumber ?? pageNumber
    const nextPageSize = nextFilters.pageSize ?? pageSize
    const nextSearch = nextFilters.search ?? search
    const nextStatusFilter = nextFilters.statusFilter ?? statusFilter
    const nextSelectedUserId = nextFilters.selectedUserId === undefined
      ? selectedUserId
      : nextFilters.selectedUserId
    const nextParams = new URLSearchParams()

    if (nextPageNumber !== 1) {
      nextParams.set('page', nextPageNumber.toString())
    }

    if (nextPageSize !== 20) {
      nextParams.set('pageSize', nextPageSize.toString())
    }

    const trimmedSearch = nextSearch.trim()
    if (trimmedSearch) {
      nextParams.set('search', trimmedSearch)
    }

    if (nextStatusFilter !== 'all') {
      nextParams.set('status', nextStatusFilter)
    }

    if (nextSelectedUserId) {
      nextParams.set('userId', nextSelectedUserId)
    }

    setSearchParams(nextParams, { replace: true })
  }, [pageNumber, pageSize, search, selectedUserId, setSearchParams, statusFilter])

  const loadUsers = useCallback(() => (
    getAdminUsers({
      page: pageNumber,
      pageSize,
      search: debouncedSearch,
      status: statusFilter,
    })
  ), [debouncedSearch, pageNumber, pageSize, statusFilter])

  const {
    data: usersPage,
    error: loadError,
    isLoading,
    reload: reloadUsers,
  } = useRequestQuery<AdminUsersPageResult>({
    clearDataOnLoad: false,
    getErrorMessage: toReadableAdminUsersError,
    load: loadUsers,
  })

  const loadSelectedUser = useCallback(() => {
    if (!selectedUserId) {
      return Promise.reject(new Error('User ID is required.'))
    }

    return getAdminUser(selectedUserId)
  }, [selectedUserId])

  const {
    data: loadedSelectedUser,
    error: selectedUserError,
    isLoading: isLoadingSelectedUser,
    reload: reloadSelectedUser,
    reset: resetSelectedUser,
  } = useRequestQuery<AdminUser>({
    clearDataOnLoad: false,
    enabled: Boolean(selectedUserId),
    getErrorMessage: toReadableAdminUsersError,
    load: loadSelectedUser,
  })

  useEffect(() => {
    if (!toastMessage) {
      return
    }

    const showNotificationTimer = window.setTimeout(() => {
      setIsTableNotificationVisible(true)
    }, 50)
    const hideNotificationTimer = window.setTimeout(() => {
      setIsTableNotificationVisible(false)
    }, 5000)
    const clearNotificationTimer = window.setTimeout(() => {
      setToastMessage('')
    }, 6000)

    return () => {
      window.clearTimeout(showNotificationTimer)
      window.clearTimeout(hideNotificationTimer)
      window.clearTimeout(clearNotificationTimer)
    }
  }, [toastMessage])

  function handlePageSizeChange(nextPageSize: number) {
    updateUserFilters({
      pageNumber: 1,
      pageSize: nextPageSize,
      selectedUserId: null,
    })
    resetUserDrawerState()
  }

  const selectedUser = loadedSelectedUser?.userId === selectedUserId
    ? loadedSelectedUser
    : selectedUserPreview?.userId === selectedUserId
      ? selectedUserPreview
      : null
  const canDeactivateSelectedUser = Boolean(
    selectedUser?.isActive && currentUserId !== selectedUser.userId,
  )
  const canReactivateSelectedUser = Boolean(selectedUser && !selectedUser.isActive)
  const canViewOwnedProjects = Boolean(selectedUser && selectedUser.ownedProjectCount > 0)

  function selectUser(user: AdminUser) {
    updateUserFilters({ selectedUserId: user.userId })
    setSelectedUserPreview(user)
  }

  const resetUserDrawerState = useCallback(() => {
    setSelectedUserPreview(null)
    resetSelectedUser(null)
  }, [resetSelectedUser])

  const closeUserDrawer = useCallback(() => {
    updateUserFilters({ selectedUserId: null })
    resetUserDrawerState()
  }, [resetUserDrawerState, updateUserFilters])

  useEffect(() => {
    if (!selectedUserId || pendingAction) {
      return undefined
    }

    function handleUserDrawerKeyDown(event: KeyboardEvent) {
      if (event.key !== 'Escape') {
        return
      }

      event.preventDefault()
      closeUserDrawer()
    }

    document.addEventListener('keydown', handleUserDrawerKeyDown)

    return () => {
      document.removeEventListener('keydown', handleUserDrawerKeyDown)
    }
  }, [closeUserDrawer, pendingAction, selectedUserId])

  function viewOwnedProjects(user: AdminUser) {
    if (user.ownedProjectCount <= 0) {
      return
    }

    const projectsParams = new URLSearchParams({
      ownerId: user.userId,
    })

    navigate(`/administration/projects?${projectsParams}`)
  }

  async function handleConfirmAction() {
    if (!pendingAction || isUpdatingUser) {
      return
    }

    const { action, user } = pendingAction
    if (action === 'deactivate' && currentUserId === user.userId) {
      setPendingAction(null)
      setActionError('')
      return
    }

    setIsUpdatingUser(true)
    setActionError('')

    try {
      if (action === 'deactivate') {
        await deactivateAdminUser(user.userId)
      } else {
        await reactivateAdminUser(user.userId)
      }

      setIsTableNotificationVisible(false)
      setToastMessage(action === 'deactivate' ? 'User deactivated.' : 'User reactivated.')
      setPendingAction(null)
      await reloadUsers()

      if (selectedUserId === user.userId) {
        await reloadSelectedUser()
      }
    } catch (error) {
      setActionError(toReadableAdminUsersError(error))
    } finally {
      setIsUpdatingUser(false)
    }
  }

  const hasUsers = Boolean(usersPage && usersPage.totalCount > 0)
  const hasUsersOnCurrentPage = Boolean(usersPage && usersPage.items.length > 0)
  const isEmptyResult = Boolean(usersPage && usersPage.totalCount === 0)
  const isEmptyPage = Boolean(usersPage && usersPage.totalCount > 0 && usersPage.items.length === 0)
  const showInitialUsersLoading = isLoading && !usersPage
  const showUsersError = Boolean(loadError && !usersPage)
  const deactivateConflict = getDeactivateActiveProjectsConflict(actionError)

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Users</h1>
        <p className="intro">
          Manage account access and review user status.
        </p>
      </div>

      <div className="admin-users-toolbar" aria-label="User search and filters">
        <label className="admin-search-field">
          <span>Search users</span>
          <input
            type="search"
            value={search}
            placeholder="Name, username, or email"
            onChange={(event) => {
              updateUserFilters({
                pageNumber: 1,
                search: event.target.value,
                selectedUserId: null,
              })
              resetUserDrawerState()
            }}
          />
        </label>
        <label className="admin-filter-field">
          <span>Status</span>
          <select
            value={statusFilter}
            onChange={(event) => {
              updateUserFilters({
                pageNumber: 1,
                selectedUserId: null,
                statusFilter: event.target.value as AdminUserStatusFilter,
              })
              resetUserDrawerState()
            }}
          >
            <option value="all">All users</option>
            <option value="active">Active</option>
            <option value="inactive">Inactive</option>
          </select>
        </label>
      </div>

      {showInitialUsersLoading ? (
        <LoadingState
          title="Loading users"
          message="Getting user accounts."
        />
      ) : null}

      {showUsersError ? (
        <ErrorState
          title="Users unavailable"
          message={loadError}
          onRetry={() => void reloadUsers()}
        />
      ) : null}

      {!showInitialUsersLoading && !showUsersError && isEmptyResult ? (
        <EmptyState
          title="No users found"
          message="Adjust the search or status filter to broaden the results."
        />
      ) : null}

      {!showInitialUsersLoading && !showUsersError && isEmptyPage ? (
        <EmptyState
          title="No users on this page"
          message="Use pagination to return to a page with users."
        />
      ) : null}

      {toastMessage ? (
        <p
          className={[
            'toast-notification',
            'table-notification',
            'member-action-status',
            isTableNotificationVisible ? 'is-visible' : '',
          ].filter(Boolean).join(' ')}
          role="status"
        >
          {toastMessage}
        </p>
      ) : null}

      {!showInitialUsersLoading && !showUsersError && usersPage && hasUsersOnCurrentPage ? (
        <ul className="member-list admin-user-list" aria-label="Users" aria-busy={isLoading}>
          {usersPage.items.map((user) => {
            const isSelf = currentUserId === user.userId

            return (
              <li
                key={user.userId}
                className={[
                  'member-list-item',
                  user.isActive ? 'is-active-member' : 'is-inactive-member',
                  selectedUserId === user.userId ? 'member-list-item-selected' : '',
                ].filter(Boolean).join(' ')}
              >
                <button
                  type="button"
                  className="member-summary-button admin-user-summary-link"
                  aria-pressed={selectedUserId === user.userId}
                  onClick={() => selectUser(user)}
                >
                  <span className="member-profile">
                    <span className="member-avatar" aria-hidden="true">
                      {getUserInitials(user)}
                    </span>
                    <span className="member-profile-main">
                      <strong className="member-name">{getUserLabel(user)}</strong>
                      <span className="member-info-line">
                        <span className="member-meta-item member-email">
                          <EmailIcon />
                          <span title={user.email || undefined}>
                            {user.email ? getUserEmailPreview(user.email) : 'No email set'}
                          </span>
                        </span>
                        <span className="member-meta-item">
                          <ProjectsIcon />
                          Owned {formatCountLabel(user.ownedProjectCount, 'project')}
                        </span>
                        <span className="member-meta-item">
                          <MembersIcon />
                          Active {formatCountLabel(user.activeMembershipCount, 'membership')}
                        </span>
                      </span>
                    </span>
                  </span>
                </button>
                <div className="member-card-side">
                  <div className="member-card-badges">
                    <span className={`member-badge member-status-${user.isActive ? 'active' : 'inactive'}`}>
                      <span aria-hidden="true" />
                      {user.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </div>
                  <div className="member-item-actions">
                    {user.isActive && !isSelf ? (
                      <button
                        type="button"
                        className="member-action-icon-button member-action-icon-danger"
                        aria-label={`Deactivate ${getUserLabel(user)}`}
                        title="Deactivate user"
                        onClick={() => {
                          setActionError('')
                          setPendingAction({ action: 'deactivate', user })
                        }}
                      >
                        <DeactivateUserIcon />
                      </button>
                    ) : null}
                    {!user.isActive ? (
                      <button
                        type="button"
                        className="member-action-icon-button"
                        aria-label={`Reactivate ${getUserLabel(user)}`}
                        title="Reactivate user"
                        onClick={() => {
                          setActionError('')
                          setPendingAction({ action: 'reactivate', user })
                        }}
                      >
                        <ReactivateUserIcon />
                      </button>
                    ) : null}
                  </div>
                </div>
              </li>
            )
          })}
        </ul>
      ) : null}

      {!showInitialUsersLoading && !showUsersError && usersPage && hasUsers ? (
        <nav className="pagination-controls" aria-label="User pagination">
          <label className="pagination-page-size">
            Items per page
            <select
              value={pageSize}
              disabled={isLoading}
              onChange={(event) => handlePageSizeChange(Number(event.target.value))}
            >
              {ADMIN_USERS_PAGE_SIZE_OPTIONS.map(option => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </label>
          <div className="pagination-page-controls">
            <button
              type="button"
              disabled={usersPage.pageNumber <= 1 || isLoading}
              onClick={() => updateUserFilters({ pageNumber: Math.max(1, pageNumber - 1) })}
            >
              Previous
            </button>
            <span aria-live="polite">{getAdminUsersPaginationLabel(usersPage)}</span>
            <button
              type="button"
              disabled={usersPage.pageNumber >= usersPage.totalPages || isLoading}
              onClick={() => updateUserFilters({ pageNumber: pageNumber + 1 })}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}

      {selectedUserId ? (
        <div
          className="project-drawer-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              closeUserDrawer()
            }
          }}
        >
          <aside
            className="project-details-drawer"
            aria-labelledby="admin-user-drawer-title"
            aria-modal="true"
            role="dialog"
            tabIndex={-1}
          >
            <div className="project-drawer-header">
              <div className="project-drawer-title-row member-drawer-title-row">
                <span className="member-avatar member-drawer-avatar" aria-hidden="true">
                  {selectedUser ? getUserInitials(selectedUser) : 'U'}
                </span>
                <h2 id="admin-user-drawer-title">{selectedUser ? getUserLabel(selectedUser) : 'User details'}</h2>
                {selectedUser ? <UserStatusPill isActive={selectedUser.isActive} /> : null}
                <button
                  type="button"
                  className="project-drawer-close"
                  aria-label="Close user details"
                  onClick={closeUserDrawer}
                >
                  <CloseDrawerIcon />
                </button>
              </div>
            </div>

            <div className="project-drawer-content">
              {isLoadingSelectedUser ? (
                <LoadingState title="Loading user" message="Getting account details." />
              ) : null}

              {selectedUserError ? (
                <ErrorState
                  title="User details unavailable"
                  message={selectedUserError}
                  onRetry={() => void reloadSelectedUser()}
                />
              ) : null}

              {selectedUser ? (
                <dl
                  className={[
                    'project-drawer-facts',
                    'project-drawer-card',
                    'admin-user-drawer-facts',
                    selectedUser.isActive ? 'admin-user-drawer-facts-active' : '',
                  ].filter(Boolean).join(' ')}
                  aria-label="User facts"
                >
                  <div>
                    <dt>Email</dt>
                    <dd>{selectedUser.email?.trim() || 'Not set'}</dd>
                  </div>
                  <div>
                    <dt>Username</dt>
                    <dd>{selectedUser.userName?.trim() || 'Not set'}</dd>
                  </div>
                  <div>
                    <dt>Display name</dt>
                    <dd>{selectedUser.displayName?.trim() || 'Not set'}</dd>
                  </div>
                  <div>
                    <dt>Status</dt>
                    <dd>{selectedUser.isActive ? 'Active' : 'Inactive'}</dd>
                  </div>
                  <div>
                    <dt>Active owned</dt>
                    <dd>{formatCountLabel(selectedUser.activeOwnedProjectCount, 'project')}</dd>
                  </div>
                  <div>
                    <dt>Inactive owned</dt>
                    <dd>{formatCountLabel(selectedUser.inactiveOwnedProjectCount, 'project')}</dd>
                  </div>
                  <div>
                    <dt>Active memberships</dt>
                    <dd>{formatCountLabel(selectedUser.activeMembershipCount, 'membership')}</dd>
                  </div>
                  <div>
                    <dt>Inactive memberships</dt>
                    <dd>{formatCountLabel(selectedUser.inactiveMembershipCount, 'membership')}</dd>
                  </div>
                  <div>
                    <dt>Deactivated projects history</dt>
                    <dd>{formatCountLabel(selectedUser.deactivatedProjectsCount, 'project')}</dd>
                  </div>
                  <div>
                    <dt>Created</dt>
                    <dd>{formatAdminDate(selectedUser.createdAt)}</dd>
                  </div>
                  {!selectedUser.isActive ? (
                    <div>
                      <dt>Deactivated</dt>
                      <dd>{formatAdminDate(selectedUser.deactivatedAt)}</dd>
                    </div>
                  ) : null}
                  <div>
                    <dt>Last updated</dt>
                    <dd>{formatAdminDate(selectedUser.updatedAt)}</dd>
                  </div>
                </dl>
              ) : null}

              {selectedUser && (canViewOwnedProjects || canDeactivateSelectedUser || canReactivateSelectedUser) ? (
                <div className="member-drawer-actions">
                  {canViewOwnedProjects ? (
                    <button
                      type="button"
                      className="admin-owned-projects-button"
                      aria-label="View owned projects"
                      onClick={() => viewOwnedProjects(selectedUser)}
                    >
                      View Owned Projects
                    </button>
                  ) : null}
                  {canDeactivateSelectedUser ? (
                    <button
                      type="button"
                      className="danger-button"
                      aria-label="Deactivate user"
                      disabled={isUpdatingUser}
                      onClick={() => {
                        setActionError('')
                        setPendingAction({ action: 'deactivate', user: selectedUser })
                      }}
                    >
                      Deactivate
                    </button>
                  ) : null}
                  {canReactivateSelectedUser ? (
                    <button
                      type="button"
                      className="success-button"
                      aria-label="Reactivate user"
                      disabled={isUpdatingUser}
                      onClick={() => {
                        setActionError('')
                        setPendingAction({ action: 'reactivate', user: selectedUser })
                      }}
                    >
                      Reactivate
                    </button>
                  ) : null}
                </div>
              ) : null}
            </div>
          </aside>
        </div>
      ) : null}

      {pendingAction ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="admin-user-action-confirmation-title"
            aria-describedby="admin-user-action-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="admin-user-action-confirmation-title">
              {pendingAction.action === 'deactivate' ? 'Deactivate user' : 'Reactivate user'}
            </h2>
            <p id="admin-user-action-confirmation-message">
              {pendingAction.action === 'deactivate'
                ? `Deactivate ${getUserLabel(pendingAction.user)}? They will lose access until reactivated.`
                : `Reactivate ${getUserLabel(pendingAction.user)}? They will be able to sign in again.`}
            </p>
            {deactivateConflict ? (
              <div className="profile-conflict-error admin-user-deactivation-conflict" role="alert">
                <p>{deactivateConflict.intro}</p>
                <p>{deactivateConflict.instruction}</p>
                <ul className="admin-user-deactivation-conflict-list" aria-label="Affected active projects">
                  {deactivateConflict.projectNames.map((projectName) => (
                    <li key={projectName}>{projectName}</li>
                  ))}
                </ul>
              </div>
            ) : actionError ? (
              <p className="profile-conflict-error" role="alert">
                {actionError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                className="secondary-button"
                disabled={isUpdatingUser}
                onClick={() => {
                  setPendingAction(null)
                  setActionError('')
                }}
              >
                Cancel
              </button>
              <button
                type="button"
                className={pendingAction.action === 'deactivate' ? 'danger-button' : 'success-button'}
                disabled={isUpdatingUser}
                onClick={() => void handleConfirmAction()}
              >
                {isUpdatingUser
                  ? 'Updating...'
                  : pendingAction.action === 'deactivate'
                    ? 'Deactivate'
                    : 'Reactivate'}
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </section>
  )
}

export function AdminProjectsPage() {
  const location = useLocation()
  const [searchParams, setSearchParams] = useSearchParams()
  const pageNumber = getPositiveIntegerSearchParam(searchParams, 'page', 1)
  const pageSize = getPositiveIntegerSearchParam(searchParams, 'pageSize', 20)
  const search = searchParams.get('search') ?? ''
  const statusFilter = getAdminProjectStatusSearchParam(searchParams)
  const ownerId = searchParams.get('ownerId') ?? ''
  const [selectedProject, setSelectedProject] = useState<AdminProject | null>(null)
  const debouncedSearch = useDebouncedValue(search)

  function updateProjectFilters(nextFilters: {
    ownerId?: string
    pageNumber?: number
    pageSize?: number
    search?: string
    statusFilter?: AdminProjectStatusFilter
  }) {
    const nextPageNumber = nextFilters.pageNumber ?? pageNumber
    const nextPageSize = nextFilters.pageSize ?? pageSize
    const nextSearch = nextFilters.search ?? search
    const nextStatusFilter = nextFilters.statusFilter ?? statusFilter
    const nextOwnerId = nextFilters.ownerId ?? ownerId
    const nextParams = new URLSearchParams()

    if (nextPageNumber !== 1) {
      nextParams.set('page', nextPageNumber.toString())
    }

    if (nextPageSize !== 20) {
      nextParams.set('pageSize', nextPageSize.toString())
    }

    const trimmedSearch = nextSearch.trim()
    if (trimmedSearch) {
      nextParams.set('search', trimmedSearch)
    }

    if (nextStatusFilter !== 'all') {
      nextParams.set('status', nextStatusFilter)
    }

    const trimmedOwnerId = nextOwnerId.trim()
    if (trimmedOwnerId) {
      nextParams.set('ownerId', trimmedOwnerId)
    }

    setSearchParams(nextParams, { replace: true })
  }

  const loadProjects = useCallback(() => (
    getAdminProjects({
      page: pageNumber,
      pageSize,
      search: debouncedSearch,
      status: statusFilter,
      ownerId,
    })
  ), [debouncedSearch, ownerId, pageNumber, pageSize, statusFilter])

  const {
    data: projectsPage,
    error: loadError,
    isLoading,
    reload: reloadProjects,
  } = useRequestQuery<AdminProjectsPageResult>({
    clearDataOnLoad: false,
    getErrorMessage: toReadableAdminProjectsError,
    load: loadProjects,
  })

  const hasProjects = Boolean(projectsPage && projectsPage.totalCount > 0)
  const hasProjectsOnCurrentPage = Boolean(projectsPage && projectsPage.items.length > 0)
  const isEmptyResult = Boolean(projectsPage && projectsPage.totalCount === 0)
  const isEmptyPage = Boolean(projectsPage && projectsPage.totalCount > 0 && projectsPage.items.length === 0)
  const showInitialProjectsLoading = isLoading && !projectsPage
  const showProjectsError = Boolean(loadError && !projectsPage)

  function closeProjectDrawer() {
    setSelectedProject(null)
  }

  useEffect(() => {
    if (!selectedProject) {
      return undefined
    }

    function handleProjectDrawerKeyDown(event: KeyboardEvent) {
      if (event.key !== 'Escape') {
        return
      }

      event.preventDefault()
      closeProjectDrawer()
    }

    document.addEventListener('keydown', handleProjectDrawerKeyDown)

    return () => {
      document.removeEventListener('keydown', handleProjectDrawerKeyDown)
    }
  }, [selectedProject])

  function clearOwnerFilter() {
    updateProjectFilters({ ownerId: '', pageNumber: 1 })
    closeProjectDrawer()
  }

  return (
    <section className="page-panel admin-page-panel">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>Projects</h1>
        <p className="intro">
          Review project ownership, membership, and lifecycle state across the workspace.
        </p>
      </div>

      <div
        className={[
          'admin-users-toolbar',
          'admin-projects-toolbar',
          ownerId.trim() ? 'has-owner-filter' : '',
        ].filter(Boolean).join(' ')}
        aria-label="Project search and filters"
      >
        <label className="admin-search-field">
          <span>Search projects</span>
          <input
            type="search"
            value={search}
            placeholder="Name, owner, or description"
            onChange={(event) => {
              updateProjectFilters({ pageNumber: 1, search: event.target.value })
              closeProjectDrawer()
            }}
          />
        </label>
        <label className="admin-filter-field">
          <span>Status</span>
          <select
            value={statusFilter}
            onChange={(event) => {
              updateProjectFilters({
                pageNumber: 1,
                statusFilter: event.target.value as AdminProjectStatusFilter,
              })
              closeProjectDrawer()
            }}
          >
            <option value="all">All projects</option>
            <option value="active">Active</option>
            <option value="inactive">Inactive</option>
          </select>
        </label>
        {ownerId.trim() ? (
          <button
            type="button"
            className="secondary-button admin-clear-owner-filter-button"
            aria-label="Clear owner filter"
            onClick={clearOwnerFilter}
          >
            Clear Owner Filter
          </button>
        ) : null}
      </div>

      {showInitialProjectsLoading ? (
        <LoadingState title="Loading projects" message="Getting project governance data." />
      ) : null}

      {showProjectsError ? (
        <ErrorState
          title="Projects unavailable"
          message={loadError}
          onRetry={() => void reloadProjects()}
        />
      ) : null}

      {!showInitialProjectsLoading && !showProjectsError && isEmptyResult ? (
        <EmptyState
          title="No projects found"
          message="Projects will appear here when users create them."
        />
      ) : null}

      {!showInitialProjectsLoading && !showProjectsError && isEmptyPage ? (
        <EmptyState
          title="No projects on this page"
          message="Use pagination to return to a page with projects."
        />
      ) : null}

      {!showInitialProjectsLoading && !showProjectsError && projectsPage && hasProjectsOnCurrentPage ? (
        <ul className="member-list admin-project-list" aria-label="Projects" aria-busy={isLoading}>
          {projectsPage.items.map((project) => (
            <li
              key={project.projectId}
              className={[
                'member-list-item',
                project.isActive ? 'is-active-member' : 'is-inactive-member',
              ].filter(Boolean).join(' ')}
            >
              <button
                type="button"
                className="member-summary-button admin-user-summary-link"
                aria-pressed={selectedProject?.projectId === project.projectId}
                onClick={() => setSelectedProject(project)}
              >
                <span className="member-profile">
                  <span className="member-avatar" aria-hidden="true">
                    {getInitials(project.projectName)}
                  </span>
                  <span className="member-profile-main">
                    <strong className="member-name">{project.projectName}</strong>
                    <span className="member-info-line admin-project-meta-line">
                      <span className="member-meta-item">
                        <OwnerIcon />
                        <span title={`Owner ${getOwnerLabel(project)}`}>
                          {getOwnerLabel(project)}
                        </span>
                      </span>
                      <span className="member-meta-item">
                        <MembersIcon />
                        <span title={formatCountLabel(project.activeMemberCount, 'active member')}>
                          {formatCountLabel(project.activeMemberCount, 'active member')}
                        </span>
                      </span>
                      <span className="member-meta-item">
                        <CalendarIcon />
                        <span title={`Updated ${formatAdminDate(project.updatedAt)}`}>
                          Updated {formatAdminDate(project.updatedAt)}
                        </span>
                      </span>
                    </span>
                  </span>
                </span>
              </button>
              <div className="member-card-side">
                <div className="member-card-badges">
                  <span className={`member-badge member-status-${project.isActive ? 'active' : 'inactive'}`}>
                    <span aria-hidden="true" />
                    {project.isActive ? 'Active' : 'Inactive'}
                  </span>
                  {project.ownerIsActive === false ? (
                    <span className="member-badge member-status-inactive">
                      <span aria-hidden="true" />
                      Inactive owner
                    </span>
                  ) : null}
                </div>
              </div>
            </li>
          ))}
        </ul>
      ) : null}

      {!showInitialProjectsLoading && !showProjectsError && projectsPage && hasProjects ? (
        <nav className="pagination-controls" aria-label="Project administration pagination">
          <label className="pagination-page-size">
            Items per page
            <select
              value={pageSize}
              disabled={isLoading}
              onChange={(event) => {
                updateProjectFilters({ pageNumber: 1, pageSize: Number(event.target.value) })
                closeProjectDrawer()
              }}
            >
              {ADMIN_PROJECTS_PAGE_SIZE_OPTIONS.map(option => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </label>
          <div className="pagination-page-controls">
            <button
              type="button"
              disabled={projectsPage.pageNumber <= 1 || isLoading}
              onClick={() => {
                closeProjectDrawer()
                updateProjectFilters({ pageNumber: Math.max(1, pageNumber - 1) })
              }}
            >
              Previous
            </button>
            <span aria-live="polite">
              Page {projectsPage.pageNumber} of {projectsPage.totalPages} - {formatCountLabel(projectsPage.totalCount, 'project')}
            </span>
            <button
              type="button"
              disabled={projectsPage.pageNumber >= projectsPage.totalPages || isLoading}
              onClick={() => {
                closeProjectDrawer()
                updateProjectFilters({ pageNumber: pageNumber + 1 })
              }}
            >
              Next
            </button>
          </div>
        </nav>
      ) : null}

      {selectedProject ? (
        <div
          className="project-drawer-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              closeProjectDrawer()
            }
          }}
        >
          <aside
            className="project-details-drawer"
            aria-labelledby="admin-project-drawer-title"
            aria-modal="true"
            role="dialog"
            tabIndex={-1}
          >
            <div className="project-drawer-header">
              <div className="project-drawer-title-row member-drawer-title-row">
                <span className="member-avatar member-drawer-avatar" aria-hidden="true">
                  {getInitials(selectedProject.projectName)}
                </span>
                <h2 id="admin-project-drawer-title">{selectedProject.projectName}</h2>
                <span className={`member-badge member-status-${selectedProject.isActive ? 'active' : 'inactive'}`}>
                  <span aria-hidden="true" />
                  {selectedProject.isActive ? 'Active' : 'Inactive'}
                </span>
                <button
                  type="button"
                  className="project-drawer-close"
                  aria-label="Close project overview"
                  onClick={closeProjectDrawer}
                >
                  <CloseDrawerIcon />
                </button>
              </div>
            </div>

            <div className="project-drawer-content">
              {selectedProject.description.trim() ? (
                <section className="project-drawer-card project-drawer-description-card">
                  <p className="project-drawer-description">{selectedProject.description}</p>
                </section>
              ) : null}

              <dl
                className="project-drawer-facts project-drawer-card"
                aria-label="Project overview facts"
              >
                <div>
                  <dt>Owner</dt>
                  <dd>{getOwnerLabel(selectedProject)}</dd>
                </div>
                <div>
                  <dt>Owner status</dt>
                  <dd>{selectedProject.ownerIsActive === false ? 'Inactive' : 'Active'}</dd>
                </div>
                <div>
                  <dt>Members</dt>
                  <dd>{formatCountLabel(selectedProject.memberCount, 'member')}</dd>
                </div>
                <div>
                  <dt>Active members</dt>
                  <dd>{formatCountLabel(selectedProject.activeMemberCount, 'member')}</dd>
                </div>
                <div>
                  <dt>Boards</dt>
                  <dd>{formatCountLabel(selectedProject.boardCount, 'board')}</dd>
                </div>
                <div>
                  <dt>Created</dt>
                  <dd>{formatAdminDate(selectedProject.createdAt)}</dd>
                </div>
                <div>
                  <dt>Updated</dt>
                  <dd>{formatAdminDate(selectedProject.updatedAt)}</dd>
                </div>
                {selectedProject.deactivatedAt ? (
                  <div>
                    <dt>Deactivated</dt>
                    <dd>{formatAdminDate(selectedProject.deactivatedAt)}</dd>
                  </div>
                ) : null}
              </dl>

              <div className="member-drawer-actions">
                <Link
                  className="button-link primary-button-link"
                  to={{
                    pathname: `/administration/projects/${selectedProject.projectId}`,
                    search: location.search,
                  }}
                >
                  View Details
                </Link>
              </div>
            </div>
          </aside>
        </div>
      ) : null}
    </section>
  )
}

export function AdminProjectDetailsPage() {
  const { projectId } = useParams()
  const location = useLocation()
  const [memberPageNumber, setMemberPageNumber] = useState(1)
  const [memberPageSize, setMemberPageSize] = useState(20)
  const [memberSearch, setMemberSearch] = useState('')
  const [memberStatusFilter, setMemberStatusFilter] = useState<ProjectMemberStatusFilter>('all')
  const [ownerCandidatePageNumber, setOwnerCandidatePageNumber] = useState(1)
  const [ownerCandidateSearch, setOwnerCandidateSearch] = useState('')
  const [isOwnerTransferModalOpen, setIsOwnerTransferModalOpen] = useState(false)
  const [pendingOwner, setPendingOwner] = useState<{ userId: string, label: string } | null>(null)
  const [ownershipError, setOwnershipError] = useState('')
  const [toastMessage, setToastMessage] = useState('')
  const [isTransferringOwnership, setIsTransferringOwnership] = useState(false)
  const debouncedMemberSearch = useDebouncedValue(memberSearch)
  const debouncedOwnerCandidateSearch = useDebouncedValue(ownerCandidateSearch)
  const trimmedOwnerCandidateSearch = ownerCandidateSearch.trim()
  const hasValidOwnerCandidateSearch = trimmedOwnerCandidateSearch.length >= 2
  const canSearchOwnerCandidates = debouncedOwnerCandidateSearch.trim().length >= 2
  const adminProjectId = projectId ?? ''

  const loadProject = useCallback(() => (
    getAdminProject(adminProjectId)
  ), [adminProjectId])

  const loadMembers = useCallback(() => (
    getAdminProjectMembers(
      adminProjectId,
      memberPageNumber,
      memberPageSize,
      debouncedMemberSearch,
      memberStatusFilter,
    )
  ), [adminProjectId, debouncedMemberSearch, memberPageNumber, memberPageSize, memberStatusFilter])

  const loadOwnerCandidates = useCallback(() => (
    getAdminUserLookup({
      page: ownerCandidatePageNumber,
      pageSize: ADMIN_OWNER_CANDIDATES_PAGE_SIZE,
      search: debouncedOwnerCandidateSearch,
    })
  ), [debouncedOwnerCandidateSearch, ownerCandidatePageNumber])

  const {
    data: project,
    error: projectError,
    isLoading: isLoadingProject,
    reload: reloadProject,
  } = useRequestQuery<AdminProject>({
    clearDataOnLoad: false,
    getErrorMessage: toReadableAdminProjectsError,
    load: loadProject,
  })

  const {
    data: membersPage,
    error: membersError,
    isLoading: isLoadingMembers,
    reload: reloadMembers,
  } = useRequestQuery<AdminProjectMembersPageResult>({
    clearDataOnLoad: false,
    getErrorMessage: toReadableAdminProjectsError,
    load: loadMembers,
  })

  const {
    data: ownerCandidatesPage,
    error: ownerCandidatesError,
    isLoading: isLoadingOwnerCandidates,
    reload: reloadOwnerCandidates,
  } = useRequestQuery<AdminUserLookupPageResult>({
    enabled: isOwnerTransferModalOpen && canSearchOwnerCandidates,
    clearDataOnLoad: false,
    getErrorMessage: toReadableAdminUsersError,
    load: loadOwnerCandidates,
  })

  useEffect(() => {
    if (!toastMessage) {
      return
    }

    const toastTimer = window.setTimeout(() => {
      setToastMessage('')
    }, 4000)

    return () => window.clearTimeout(toastTimer)
  }, [toastMessage])

  async function confirmOwnershipTransfer() {
    if (!pendingOwner || isTransferringOwnership) {
      return
    }

    setIsTransferringOwnership(true)
    setOwnershipError('')

    try {
      await transferAdminProjectOwnership(adminProjectId, pendingOwner.userId)
      setToastMessage('Project owner updated.')
      setPendingOwner(null)
      setIsOwnerTransferModalOpen(false)
      setOwnerCandidateSearch('')
      setOwnerCandidatePageNumber(1)
      await Promise.all([reloadProject(), reloadMembers()])
    } catch (error) {
      setOwnershipError(toReadableAdminProjectsError(error))
    } finally {
      setIsTransferringOwnership(false)
    }
  }

  const hasMembers = Boolean(membersPage && membersPage.totalCount > 0)
  const hasMembersOnCurrentPage = Boolean(membersPage && membersPage.items.length > 0)
  const isEmptyMemberResult = Boolean(membersPage && membersPage.totalCount === 0)
  const isRefreshingMembers = Boolean(isLoadingMembers && membersPage)
  const showInitialMembersLoading = Boolean(isLoadingMembers && !membersPage)
  const ownerLabel = project ? getOwnerLabel(project) : ''
  const effectiveOwnerCandidatesPage = hasValidOwnerCandidateSearch ? ownerCandidatesPage : null
  const ownerCandidates = effectiveOwnerCandidatesPage?.items.filter(user => user.id !== project?.ownerId) ?? []
  const hasOwnerCandidates = ownerCandidates.length > 0
  const showInitialOwnerCandidatesLoading = Boolean(
    hasValidOwnerCandidateSearch &&
    isLoadingOwnerCandidates &&
    !effectiveOwnerCandidatesPage,
  )
  const showOwnerCandidatesEmpty = Boolean(
    isOwnerTransferModalOpen &&
    effectiveOwnerCandidatesPage &&
    ownerCandidates.length === 0 &&
    !isLoadingOwnerCandidates &&
    !ownerCandidatesError,
  )
  const showOwnerCandidatePagination = Boolean(
    effectiveOwnerCandidatesPage &&
    effectiveOwnerCandidatesPage.totalCount > 0 &&
    (hasOwnerCandidates || effectiveOwnerCandidatesPage.totalPages > 1),
  )

  function openOwnerTransferModal() {
    setOwnershipError('')
    setOwnerCandidateSearch('')
    setOwnerCandidatePageNumber(1)
    setIsOwnerTransferModalOpen(true)
  }

  function closeOwnerTransferModal() {
    setIsOwnerTransferModalOpen(false)
    setOwnershipError('')
    setOwnerCandidateSearch('')
    setOwnerCandidatePageNumber(1)
  }

  return (
    <div className="action-rail-shell">
      <section className="page-panel admin-page-panel has-fixed-action-rail">
      <div className="admin-page-header">
        <p className="eyebrow">Administrator</p>
        <h1>{project?.projectName ?? 'Project details'}</h1>
        {project ? (
          <p className="intro">{project.description || 'No description set.'}</p>
        ) : null}
      </div>

      {toastMessage ? (
        <p className="toast-notification" role="status">
          {toastMessage}
        </p>
      ) : null}

      {isLoadingProject ? (
        <LoadingState title="Loading project" message="Getting project details." />
      ) : null}

      {!isLoadingProject && projectError ? (
        <ErrorState
          title="Project unavailable"
          message={projectError}
          onRetry={() => void reloadProject()}
        />
      ) : null}

      {!isLoadingProject && !projectError && project ? (
        <div className="project-details-groups">
          <section aria-labelledby="admin-project-overview-title">
            <h2 id="admin-project-overview-title">Overview</h2>
            <dl className="project-overview-details">
              <div>
                <dt>Status</dt>
                <dd>{project.isActive ? 'Active' : 'Inactive'}</dd>
              </div>
              <div>
                <dt>Owner</dt>
                <dd>{ownerLabel}</dd>
              </div>
              <div>
                <dt>Owner status</dt>
                <dd>{project.ownerIsActive === false ? 'Inactive' : 'Active'}</dd>
              </div>
              <div>
                <dt>Boards</dt>
                <dd>{formatCountLabel(project.boardCount, 'board')}</dd>
              </div>
              <div>
                <dt>Members</dt>
                <dd>{formatCountLabel(project.memberCount, 'member')}</dd>
              </div>
              <div>
                <dt>Active members</dt>
                <dd>{formatCountLabel(project.activeMemberCount, 'member')}</dd>
              </div>
              <div>
                <dt>Start date</dt>
                <dd>{formatAdminDate(project.startDate)}</dd>
              </div>
              <div>
                <dt>End date</dt>
                <dd>{formatAdminDate(project.endDate)}</dd>
              </div>
              <div>
                <dt>Created</dt>
                <dd>{formatAdminDate(project.createdAt)}</dd>
              </div>
              <div>
                <dt>Updated</dt>
                <dd>{formatAdminDate(project.updatedAt)}</dd>
              </div>
              {!project.isActive ? (
                <div>
                  <dt>Deactivated</dt>
                  <dd>{formatAdminDate(project.deactivatedAt)}</dd>
                </div>
              ) : null}
            </dl>
          </section>

          <section
            className="project-members-section admin-project-members-section"
            aria-labelledby="admin-project-members-title"
          >
            <div className="projects-header">
              <div>
                <h2 id="admin-project-members-title">Members</h2>
              </div>
            </div>

            <div
              className="admin-users-toolbar admin-project-members-toolbar"
              aria-label="Project member search"
            >
              <label className="admin-search-field">
                <span>Search members</span>
                <input
                  type="search"
                  value={memberSearch}
                  placeholder="Name, email, or role"
                  onChange={(event) => {
                    setMemberSearch(event.target.value)
                    setMemberPageNumber(1)
                  }}
                />
              </label>
              <label className="admin-filter-field">
                <span>Status</span>
                <select
                  value={memberStatusFilter}
                  onChange={(event) => {
                    setMemberStatusFilter(event.target.value as ProjectMemberStatusFilter)
                    setMemberPageNumber(1)
                  }}
                >
                  <option value="all">All members</option>
                  <option value="active">Active</option>
                  <option value="inactive">Inactive</option>
                </select>
              </label>
            </div>

            <div
              className={[
                'member-results-region',
                isRefreshingMembers ? 'is-refreshing-members' : '',
              ].filter(Boolean).join(' ')}
              aria-busy={isRefreshingMembers}
            >
              {showInitialMembersLoading ? (
                <LoadingState title="Loading members" message="Getting project membership." />
              ) : null}

              {!isLoadingMembers && membersError ? (
                <ErrorState
                  title="Members unavailable"
                  message={membersError}
                  onRetry={() => void reloadMembers()}
                />
              ) : null}

              {!isLoadingMembers && !membersError && isEmptyMemberResult ? (
                <EmptyState
                  title="No members found"
                  message="Adjust the search to broaden the results."
                />
              ) : null}

              {!membersError && membersPage && hasMembersOnCurrentPage ? (
                <ul className="member-list" aria-label="Project members">
                  {membersPage.items.map((member) => {
                    const memberLabel = getMemberLabel(member)
                    const isOwner = project.ownerId === member.userId

                    return (
                      <li
                        key={member.userId}
                        className={[
                          'member-list-item',
                          member.isActive ? 'is-active-member' : 'is-inactive-member',
                        ].filter(Boolean).join(' ')}
                      >
                        <div className="member-profile">
                          <span className="member-avatar" aria-hidden="true">
                            {getInitials(memberLabel)}
                          </span>
                          <span className="member-profile-main">
                            <strong className="member-name">{memberLabel}</strong>
                            <span className="member-info-line">
                              <span className="member-meta-item member-email">
                                <EmailIcon />
                                <span title={member.email || undefined}>
                                  {member.email ? getUserEmailPreview(member.email) : 'No email set'}
                                </span>
                              </span>
                              {member.isActive ? (
                                <span className="member-meta-item">
                                  <CalendarIcon />
                                  Joined {formatAdminDate(member.joinedAt)}
                                </span>
                              ) : null}
                              {!member.isActive && member.leftAt ? (
                                <span className="member-meta-item member-left-date">
                                  <CalendarIcon />
                                  Left {formatAdminDate(member.leftAt)}
                                </span>
                              ) : null}
                            </span>
                          </span>
                        </div>
                        <div className="member-card-side">
                          <div className="member-card-badges">
                            <span className={`member-badge member-status-${member.isActive ? 'active' : 'inactive'}`}>
                              <span aria-hidden="true" />
                              {member.isActive ? 'Active' : 'Inactive'}
                            </span>
                            <span className="member-badge">
                              <span aria-hidden="true" />
                              {isOwner ? 'Owner' : member.projectRole}
                            </span>
                          </div>
                          {!isOwner ? (
                            <div className="member-item-actions">
                              <button
                                type="button"
                                className="member-action-icon-button ownership-transfer-icon-button"
                                aria-label={`Transfer ownership to ${memberLabel}`}
                                title="Transfer ownership"
                                disabled={isTransferringOwnership}
                                onClick={() => {
                                  setOwnershipError('')
                                  setPendingOwner({ userId: member.userId, label: memberLabel })
                                }}
                              >
                                <TransferOwnershipIcon />
                              </button>
                            </div>
                          ) : null}
                        </div>
                      </li>
                    )
                  })}
                </ul>
              ) : null}

              {!membersError && membersPage && hasMembers ? (
                <nav className="pagination-controls" aria-label="Project member pagination">
                  <label className="pagination-page-size">
                    Items per page
                    <select
                      value={memberPageSize}
                      disabled={isLoadingMembers}
                      onChange={(event) => {
                        setMemberPageSize(Number(event.target.value))
                        setMemberPageNumber(1)
                      }}
                    >
                      {ADMIN_PROJECT_MEMBERS_PAGE_SIZE_OPTIONS.map(option => (
                        <option key={option} value={option}>
                          {option}
                        </option>
                      ))}
                    </select>
                  </label>
                  <div className="pagination-page-controls">
                    <button
                      type="button"
                      disabled={membersPage.pageNumber <= 1 || isLoadingMembers}
                      onClick={() => setMemberPageNumber(currentPage => Math.max(1, currentPage - 1))}
                    >
                      Previous
                    </button>
                    <span aria-live="polite">
                      Page {membersPage.pageNumber} of {membersPage.totalPages} - {formatCountLabel(membersPage.totalCount, 'member')}
                    </span>
                    <button
                      type="button"
                      disabled={membersPage.pageNumber >= membersPage.totalPages || isLoadingMembers}
                      onClick={() => setMemberPageNumber(currentPage => currentPage + 1)}
                    >
                      Next
                    </button>
                  </div>
                </nav>
              ) : null}
            </div>
          </section>
        </div>
      ) : null}

      {isOwnerTransferModalOpen ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="create-project-modal add-member-modal owner-transfer-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="admin-owner-transfer-modal-title"
          >
            <div className="modal-header">
              <div>
                <p className="eyebrow">Governance action</p>
                <h2 id="admin-owner-transfer-modal-title">Transfer ownership</h2>
              </div>
            </div>

            <form
              className="member-management-panel"
              role="search"
              aria-label="Ownership candidate search"
              onSubmit={(event) => {
                event.preventDefault()
              }}
            >
              <label className="form-field">
                Find active users
                <input
                  type="search"
                  value={ownerCandidateSearch}
                  placeholder="Name, email, or username"
                  onChange={(event) => {
                    setOwnerCandidateSearch(event.target.value)
                    setOwnerCandidatePageNumber(1)
                  }}
                />
              </label>
            </form>

            {trimmedOwnerCandidateSearch.length > 0 && trimmedOwnerCandidateSearch.length < 2 ? (
              <p className="member-action-hint">Enter at least 2 characters to search.</p>
            ) : null}

            {showInitialOwnerCandidatesLoading ? (
              <LoadingState title="Loading users" message="Finding active users." />
            ) : null}

            {hasValidOwnerCandidateSearch && !isLoadingOwnerCandidates && ownerCandidatesError ? (
              <ErrorState
                title="Users unavailable"
                message={ownerCandidatesError}
                onRetry={() => void reloadOwnerCandidates()}
              />
            ) : null}

            {showOwnerCandidatesEmpty ? (
              <EmptyState
                title="No eligible users found"
                message="Adjust the search to find an active user who is not the current owner."
              />
            ) : null}

            {!ownerCandidatesError && hasOwnerCandidates ? (
              <ul className="available-user-list owner-candidate-list" aria-label="Ownership candidates">
                {ownerCandidates.map((user) => {
                  const userLabel = getLookupUserLabel(user)

                  return (
                    <li key={user.id} className="available-user-list-item">
                      <div className="available-user-option">
                        <span>
                          <strong>{userLabel}</strong>
                          <span>{user.email?.trim() || user.id}</span>
                        </span>
                        <button
                          type="button"
                          className="add-member-icon-button ownership-transfer-icon-button"
                          aria-label={`Transfer ownership to ${userLabel}`}
                          title="Transfer ownership"
                          onClick={() => {
                            setOwnershipError('')
                            setPendingOwner({ userId: user.id, label: userLabel })
                          }}
                        >
                          <TransferOwnershipIcon />
                        </button>
                      </div>
                    </li>
                  )
                })}
              </ul>
            ) : null}

            {!ownerCandidatesError && effectiveOwnerCandidatesPage && showOwnerCandidatePagination ? (
              <nav className="pagination-controls" aria-label="Ownership candidate pagination">
                <div className="pagination-page-controls">
                  <button
                    type="button"
                    disabled={effectiveOwnerCandidatesPage.pageNumber <= 1 || isLoadingOwnerCandidates}
                    onClick={() => setOwnerCandidatePageNumber(currentPage => Math.max(1, currentPage - 1))}
                  >
                    Previous
                  </button>
                  <span aria-live="polite">
                    Page {effectiveOwnerCandidatesPage.pageNumber} of {effectiveOwnerCandidatesPage.totalPages} - {formatCountLabel(effectiveOwnerCandidatesPage.totalCount, 'active user')}
                  </span>
                  <button
                    type="button"
                    disabled={effectiveOwnerCandidatesPage.pageNumber >= effectiveOwnerCandidatesPage.totalPages || isLoadingOwnerCandidates}
                    onClick={() => setOwnerCandidatePageNumber(currentPage => currentPage + 1)}
                  >
                    Next
                  </button>
                </div>
              </nav>
            ) : null}

            <div className="modal-actions add-member-modal-actions">
              <button
                type="button"
                className="secondary-button"
                onClick={closeOwnerTransferModal}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {pendingOwner ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="admin-project-owner-confirmation-title"
            aria-describedby="admin-project-owner-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="admin-project-owner-confirmation-title">Transfer ownership</h2>
            <p id="admin-project-owner-confirmation-message">
              Transfer <strong className="ownership-transfer-highlight"><OwnershipProjectTokenIcon />{project?.projectName ?? 'this project'}</strong> to <strong className="ownership-transfer-highlight"><OwnershipPersonTokenIcon />{pendingOwner.label}</strong>? Owner-only controls will move to this member. <strong className="ownership-transfer-highlight"><OwnershipPersonTokenIcon />{ownerLabel || 'The current owner'}</strong>{project?.isActive === false ? ' will be moved to inactive members because this project is inactive.' : ' will remain an active member unless this would exceed the active project limit.'}
            </p>
            {ownershipError ? (
              <p className="profile-conflict-error" role="alert">
                {ownershipError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                className="secondary-button"
                disabled={isTransferringOwnership}
                onClick={() => {
                  setPendingOwner(null)
                  setOwnershipError('')
                }}
              >
                Cancel
              </button>
              <button
                type="button"
                disabled={isTransferringOwnership}
                onClick={() => void confirmOwnershipTransfer()}
              >
                {isTransferringOwnership ? 'Updating...' : 'Transfer'}
              </button>
            </div>
          </div>
        </div>
      ) : null}
      </section>

      <nav
        className="project-side-actions admin-project-details-rail"
        aria-label="Admin project details actions"
      >
        <button
          type="button"
          aria-label="Transfer ownership"
          className="project-side-action"
          title="Transfer ownership"
          onClick={openOwnerTransferModal}
        >
          <TransferOwnershipIcon />
        </button>
        <Link
          aria-label="Back to projects"
          className="project-side-action"
          title="Back to projects"
          to={{
            pathname: '/administration/projects',
            search: location.search,
          }}
        >
          <BackToProjectsIcon />
        </Link>
      </nav>
    </div>
  )
}
