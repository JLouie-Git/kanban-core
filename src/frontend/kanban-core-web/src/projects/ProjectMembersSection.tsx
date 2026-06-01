import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
  type KeyboardEvent as ReactKeyboardEvent,
} from 'react'
import { EmptyState, ErrorState, LoadingState } from '../components/StateComponents'
import { ApiError } from '../lib/api'
import { useRequestQuery } from '../lib/requestState'
import { useDebouncedValue } from '../lib/useDebouncedValue'
import {
  addProjectMembersBulk,
  getAvailableProjectUsers,
  getProjectMembers,
  reactivateProjectMember,
  removeProjectMember,
  type AddProjectMemberResult,
  type AvailableProjectUser,
  type AvailableProjectUsersPage,
  type ProjectMember,
  type ProjectMemberStatusFilter,
  type ProjectMembersPage,
} from './projectMembersApi'

const MEMBERS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const
const MEMBER_STATUS_FILTER_OPTIONS: Array<{ label: string, value: ProjectMemberStatusFilter }> = [
  { label: 'All users', value: 'all' },
  { label: 'Active', value: 'active' },
  { label: 'Inactive', value: 'inactive' },
]
const AVAILABLE_USERS_PAGE_SIZE = 8
const SEARCH_DEBOUNCE_MS = 350

type ProjectMembersSectionProps = {
  projectId: string | undefined
  canManageMembers?: boolean
  showIntro?: boolean
}

export type ProjectMembersSectionHandle = {
  openAddMemberModal: () => void
}

type MemberActionNotification = {
  id: number
  message: string
  isVisible: boolean
}

type MemberListQuerySnapshot = {
  pageNumber: number
  pageSize: number
  projectId: string | undefined
  search: string
  status: ProjectMemberStatusFilter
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
      <path d="M7 2v4M17 2v4M4 9h16" />
      <path d="M5 5h14a1 1 0 0 1 1 1v14H4V6a1 1 0 0 1 1-1Z" />
    </svg>
  )
}

function ExitIcon() {
  return (
    <svg className="member-meta-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M14 3h5v18h-5" />
      <path d="M10 17l5-5-5-5" />
      <path d="M15 12H3" />
    </svg>
  )
}

function UserIcon() {
  return (
    <svg className="project-drawer-fact-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="12" cy="8" r="4" />
      <path d="M4 21a8 8 0 0 1 16 0" />
    </svg>
  )
}

function RoleIcon() {
  return (
    <svg className="project-drawer-fact-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M12 3 4 7v6c0 5 3.5 7.5 8 8 4.5-.5 8-3 8-8V7Z" />
      <path d="m9 12 2 2 4-5" />
    </svg>
  )
}

function StatusIcon() {
  return (
    <svg className="project-drawer-fact-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M4 12h4l2-6 4 12 2-6h4" />
    </svg>
  )
}

function RemoveMemberIcon() {
  return (
    <svg className="member-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <circle cx="12" cy="12" r="9" />
      <path d="M8 12h8" />
    </svg>
  )
}

function ReactivateMemberIcon() {
  return (
    <svg className="member-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M20 6v5h-5" />
      <path d="M4 18v-5h5" />
      <path d="M18.2 10A7 7 0 0 0 6.5 6.8L4 9" />
      <path d="M5.8 14A7 7 0 0 0 17.5 17.2L20 15" />
    </svg>
  )
}

function toReadableMembersError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view these project members.'
    }

    if (error.status === 404) {
      return 'This project could not be found or you no longer have access to it.'
    }

    if (error.status === 409) {
      return 'Members are unavailable because this project is inactive.'
    }

    return error.message || 'Unable to load project members. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function toReadableMemberMutationError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to manage these project members.'
    }

    if (error.status === 404) {
      return 'This project or user could not be found.'
    }

    if (error.status === 409) {
      return error.message || 'This membership change conflicts with the current project state.'
    }

    if (error.status === 400) {
      const message = error.message || 'This membership change could not be completed.'

      if (message.toLowerCase().includes('inactive former member')) {
        return 'This user is an inactive former member. Reactivate them from the member list.'
      }

      return message
    }

    return error.message || 'Unable to update project members. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function isStaleReactivationError(error: unknown) {
  if (!(error instanceof ApiError)) {
    return false
  }

  const message = error.message.toLowerCase()

  return (
    error.status === 409 ||
    (error.status === 400 && message.includes('already') && message.includes('member'))
  )
}

function getMemberLabel(member: ProjectMember) {
  return (
    member.displayName?.trim() ||
    member.userName.trim() ||
    member.email.trim() ||
    member.userId
  )
}

function getMemberEmailPreview(email: string) {
  const trimmedEmail = email.trim()
  const atIndex = trimmedEmail.lastIndexOf('@')

  if (atIndex <= 0) {
    return trimmedEmail
  }

  const localPart = trimmedEmail.slice(0, atIndex)
  const domain = trimmedEmail.slice(atIndex)
  const domainParts = domain.slice(1).split('.')
  const domainName = domainParts[0] ?? ''
  const domainSuffix = domainParts.length > 1 ? `.${domainParts.slice(1).join('.')}` : ''
  const localPreview = localPart.length > 8 ? `${localPart.slice(0, 3)}...` : localPart
  const domainPreview = domainName.length > 8
    ? `@${domainName.slice(0, 3)}...${domainSuffix}`
    : domain

  if (localPreview === localPart && domainPreview === domain) {
    return trimmedEmail
  }

  return `${localPreview}${domainPreview}`
}

function getAvailableUserLabel(user: AvailableProjectUser) {
  return (
    user.displayName?.trim() ||
    user.userName.trim() ||
    user.email.trim() ||
    user.userId
  )
}

function getMemberInitials(member: ProjectMember) {
  const label = getMemberLabel(member)
  const words = label
    .split(/\s+/)
    .map(word => word.trim())
    .filter(Boolean)

  if (words.length >= 2) {
    return `${words[0][0]}${words[1][0]}`.toUpperCase()
  }

  return label.slice(0, 2).toUpperCase()
}

function formatJoinedAt(value: string) {
  return new Date(value).toLocaleDateString(undefined, {
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  })
}

function getPaginationLabel(membersPage: ProjectMembersPage) {
  if (membersPage.totalCount === 0) {
    return 'No members'
  }

  return `Page ${membersPage.pageNumber} of ${membersPage.totalPages} - ${membersPage.totalCount} member${membersPage.totalCount === 1 ? '' : 's'}`
}

function toReadableBulkAddStatus(status: AddProjectMemberResult['status']) {
  switch (status) {
    case 'AlreadyMember':
      return 'Already a member'
    case 'ReactivateRequired':
      return 'Needs reactivation'
    case 'NotFound':
      return 'User not found'
    case 'ProjectLimitReached':
      return 'Project limit reached'
    case 'Invalid':
      return 'Invalid user'
    case 'Inactive':
      return 'User is inactive'
    case 'CannotAddOwner':
      return 'Project owner cannot be added'
    case 'Conflict':
      return 'Membership conflict'
    case 'Added':
    default:
      return 'Added'
  }
}

function updateMemberInPage(
  membersPage: ProjectMembersPage | null,
  userId: string,
  updateMember: (member: ProjectMember) => ProjectMember,
) {
  if (!membersPage) {
    return membersPage
  }

  return {
    ...membersPage,
    items: membersPage.items.map(member => (
      member.userId === userId ? updateMember(member) : member
    )),
  }
}

export const ProjectMembersSection = forwardRef<ProjectMembersSectionHandle, ProjectMembersSectionProps>(function ProjectMembersSection({
  canManageMembers = true,
  projectId,
  showIntro = false,
}, ref) {
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [memberSearch, setMemberSearch] = useState('')
  const [memberStatusFilter, setMemberStatusFilter] = useState<ProjectMemberStatusFilter>('all')
  const [availableUserSearch, setAvailableUserSearch] = useState('')
  const [actionError, setActionError] = useState('')
  const [actionStatus, setActionStatus] = useState('')
  const [memberActionNotifications, setMemberActionNotifications] = useState<MemberActionNotification[]>([])
  const [bulkAddResults, setBulkAddResults] = useState<AddProjectMemberResult[]>([])
  const [isAddMemberModalOpen, setIsAddMemberModalOpen] = useState(false)
  const [pendingRemoval, setPendingRemoval] = useState<ProjectMember | null>(null)
  const [pendingReactivation, setPendingReactivation] = useState<ProjectMember | null>(null)
  const [selectedMemberId, setSelectedMemberId] = useState<string | null>(null)
  const [stagedAvailableUsers, setStagedAvailableUsers] = useState<AvailableProjectUser[]>([])
  const [updatingUserId, setUpdatingUserId] = useState('')
  const [memberResultsMinHeight, setMemberResultsMinHeight] = useState<number | null>(null)
  const memberDrawerRef = useRef<HTMLElement | null>(null)
  const memberResultsRegionRef = useRef<HTMLDivElement | null>(null)
  const memberRemovalDialogRef = useRef<HTMLDivElement | null>(null)
  const memberReactivationDialogRef = useRef<HTMLDivElement | null>(null)
  const notificationIdRef = useRef(0)
  const notificationTimerRefs = useRef<number[]>([])
  const silentRefreshVersionRef = useRef(0)
  const pendingMemberSearchScrollYRef = useRef<number | null>(null)
  const memberActionDialogOpenRef = useRef(false)
  const memberListQueryRef = useRef<MemberListQuerySnapshot>({
    pageNumber: 1,
    pageSize: 20,
    projectId: undefined,
    search: '',
    status: 'all',
  })
  const previouslyFocusedElementRef = useRef<HTMLElement | null>(null)
  const debouncedMemberSearch = useDebouncedValue(memberSearch.trim(), SEARCH_DEBOUNCE_MS)
  const debouncedAvailableUserSearch = useDebouncedValue(availableUserSearch.trim(), SEARCH_DEBOUNCE_MS)
  const trimmedDebouncedMemberSearch = debouncedMemberSearch.trim()
  const trimmedAvailableUserSearch = availableUserSearch.trim()
  const trimmedDebouncedAvailableUserSearch = debouncedAvailableUserSearch.trim()

  const openAddMemberModal = useCallback(() => {
    if (!canManageMembers || !projectId) {
      return
    }

    setActionError('')
    setActionStatus('')
    setBulkAddResults([])
    setStagedAvailableUsers([])
    setIsAddMemberModalOpen(true)
  }, [canManageMembers, projectId])

  useImperativeHandle(ref, () => ({
    openAddMemberModal,
  }), [openAddMemberModal])

  useEffect(() => {
    memberListQueryRef.current = {
      pageNumber,
      pageSize,
      projectId,
      search: trimmedDebouncedMemberSearch,
      status: memberStatusFilter,
    }
  }, [memberStatusFilter, pageNumber, pageSize, projectId, trimmedDebouncedMemberSearch])

  const loadMembers = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    return getProjectMembers(projectId, pageNumber, pageSize, trimmedDebouncedMemberSearch, memberStatusFilter)
  }, [memberStatusFilter, pageNumber, pageSize, projectId, trimmedDebouncedMemberSearch])

  const clearSelectedMemberWhenMissing = useCallback((nextMembersPage: ProjectMembersPage) => {
    setSelectedMemberId(currentSelectedMemberId => {
      if (!currentSelectedMemberId) {
        return currentSelectedMemberId
      }

      return nextMembersPage.items.some(member => member.userId === currentSelectedMemberId)
        ? currentSelectedMemberId
        : null
    })
  }, [])

  const loadAvailableUsers = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    return getAvailableProjectUsers(
      projectId,
      trimmedDebouncedAvailableUserSearch,
      1,
      AVAILABLE_USERS_PAGE_SIZE,
    )
  }, [projectId, trimmedDebouncedAvailableUserSearch])

  const {
    data: membersPage,
    error: loadError,
    isLoading,
    reload: loadMembersPage,
    setData: setMembersPage,
  } = useRequestQuery<ProjectMembersPage>({
    clearDataOnLoad: false,
    enabled: Boolean(projectId),
    getErrorMessage: toReadableMembersError,
    load: loadMembers,
    onSuccess: clearSelectedMemberWhenMissing,
  })

  const {
    data: availableUsersPage,
    error: availableUsersError,
    isLoading: isLoadingAvailableUsers,
    reload: loadAvailableUsersPage,
    reset: resetAvailableUsers,
  } = useRequestQuery<AvailableProjectUsersPage>({
    clearDataOnLoad: true,
    enabled: Boolean(
      projectId &&
      canManageMembers &&
      isAddMemberModalOpen &&
      trimmedDebouncedAvailableUserSearch.length >= 2,
    ),
    getErrorMessage: toReadableMemberMutationError,
    load: loadAvailableUsers,
  })

  useEffect(() => () => {
    notificationTimerRefs.current.forEach(timerId => window.clearTimeout(timerId))
    notificationTimerRefs.current = []
  }, [])

  function queueNotificationTimer(callback: () => void, delay: number) {
    const timerId = window.setTimeout(() => {
      callback()
      notificationTimerRefs.current = notificationTimerRefs.current.filter(currentTimerId => (
        currentTimerId !== timerId
      ))
    }, delay)

    notificationTimerRefs.current = [...notificationTimerRefs.current, timerId]
  }

  function enqueueMemberActionNotification(message: string) {
    notificationIdRef.current += 1
    const id = notificationIdRef.current

    setMemberActionNotifications(currentNotifications => [
      ...currentNotifications,
      {
        id,
        isVisible: false,
        message,
      },
    ])

    queueNotificationTimer(() => {
      setMemberActionNotifications(currentNotifications => (
        currentNotifications.map(notification => (
          notification.id === id
            ? { ...notification, isVisible: true }
            : notification
        ))
      ))
    }, 50)

    queueNotificationTimer(() => {
      setMemberActionNotifications(currentNotifications => (
        currentNotifications.map(notification => (
          notification.id === id
            ? { ...notification, isVisible: false }
            : notification
        ))
      ))
    }, 5000)

    queueNotificationTimer(() => {
      setMemberActionNotifications(currentNotifications => (
        currentNotifications.filter(notification => notification.id !== id)
      ))
    }, 6000)
  }

  async function refreshMembersPageSilently() {
    const refreshQuery = memberListQueryRef.current

    if (!refreshQuery.projectId) {
      return
    }

    const refreshVersion = silentRefreshVersionRef.current + 1
    silentRefreshVersionRef.current = refreshVersion

    try {
      const refreshedMembersPage = await getProjectMembers(
        refreshQuery.projectId,
        refreshQuery.pageNumber,
        refreshQuery.pageSize,
        refreshQuery.search,
        refreshQuery.status,
      )

      const currentQuery = memberListQueryRef.current
      if (
        silentRefreshVersionRef.current === refreshVersion &&
        currentQuery.projectId === refreshQuery.projectId &&
        currentQuery.pageNumber === refreshQuery.pageNumber &&
        currentQuery.pageSize === refreshQuery.pageSize &&
        currentQuery.search === refreshQuery.search &&
        currentQuery.status === refreshQuery.status
      ) {
        clearSelectedMemberWhenMissing(refreshedMembersPage)
        setMembersPage(refreshedMembersPage)
      }
    } catch (error) {
      const currentQuery = memberListQueryRef.current
      if (
        silentRefreshVersionRef.current === refreshVersion &&
        currentQuery.projectId === refreshQuery.projectId &&
        currentQuery.pageNumber === refreshQuery.pageNumber &&
        currentQuery.pageSize === refreshQuery.pageSize &&
        currentQuery.search === refreshQuery.search &&
        currentQuery.status === refreshQuery.status
      ) {
        setActionError(toReadableMembersError(error))
      }
    }
  }

  async function handleAddSelectedMembers() {
    if (!projectId || updatingUserId || stagedAvailableUsers.length === 0) {
      return
    }

    setActionError('')
    setActionStatus('')
    setBulkAddResults([])
    setUpdatingUserId('bulk-add')

    try {
      const stagedUserIds = stagedAvailableUsers.map(user => user.userId)
      const response = await addProjectMembersBulk(projectId, stagedUserIds)
      const addedResults = response.results.filter(result => result.status === 'Added')
      const blockedResults = response.results.filter(result => result.status !== 'Added')

      setBulkAddResults(blockedResults)
      setStagedAvailableUsers(currentUsers => (
        blockedResults.length > 0
          ? currentUsers.filter(user => blockedResults.some(result => result.userId === user.userId))
          : []
      ))

      if (addedResults.length > 0) {
        const addedMessage = `${addedResults.length} member${addedResults.length === 1 ? '' : 's'} added to the project.`

        if (blockedResults.length > 0) {
          setActionStatus(addedMessage)
        } else {
          enqueueMemberActionNotification(addedMessage)
        }

        await loadMembersPage()
      }

      if (blockedResults.length > 0) {
        setActionError('Some selected users could not be added.')
        await loadAvailableUsersPage()
        return
      }

      setIsAddMemberModalOpen(false)
      setAvailableUserSearch('')
      resetAvailableUsers()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))
    } finally {
      setUpdatingUserId('')
    }
  }

  async function handleReactivateMember(member: ProjectMember) {
    if (!projectId || updatingUserId) {
      return
    }

    setActionError('')
    setUpdatingUserId(member.userId)

    try {
      await reactivateProjectMember(projectId, member.userId)
      setMembersPage(currentPage => updateMemberInPage(
        currentPage,
        member.userId,
        currentMember => ({
          ...currentMember,
          isActive: true,
          leftAt: null,
        }),
      ))
      enqueueMemberActionNotification(`${getMemberLabel(member)} reactivated.`)
      setPendingRemoval(null)
      setPendingReactivation(null)
      void refreshMembersPageSilently()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))

      if (isStaleReactivationError(error)) {
        await loadMembersPage()
        setPendingReactivation(currentPendingReactivation => (
          currentPendingReactivation?.userId === member.userId ? null : currentPendingReactivation
        ))
      }
    } finally {
      setUpdatingUserId('')
    }
  }

  async function handleReactivatePendingMember(user: AvailableProjectUser) {
    if (!projectId || updatingUserId) {
      return
    }

    setActionError('')
    setActionStatus('')
    setUpdatingUserId(user.userId)

    try {
      await reactivateProjectMember(projectId, user.userId)
      setActionStatus(`${getAvailableUserLabel(user)} reactivated.`)
      setBulkAddResults(currentResults => (
        currentResults.filter(result => result.userId !== user.userId)
      ))
      setStagedAvailableUsers(currentUsers => (
        currentUsers.filter(currentUser => currentUser.userId !== user.userId)
      ))
      await loadMembersPage()
      await loadAvailableUsersPage()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))
    } finally {
      setUpdatingUserId('')
    }
  }

  async function handleRemoveMember(member: ProjectMember) {
    if (!projectId || updatingUserId) {
      return
    }

    setActionError('')
    setUpdatingUserId(member.userId)

    try {
      await removeProjectMember(projectId, member.userId)
      const removedAt = new Date().toISOString()
      setMembersPage(currentPage => updateMemberInPage(
        currentPage,
        member.userId,
        currentMember => ({
          ...currentMember,
          isActive: false,
          leftAt: currentMember.leftAt ?? removedAt,
        }),
      ))
      enqueueMemberActionNotification(`${getMemberLabel(member)} removed from the project.`)
      setPendingRemoval(null)
      void refreshMembersPageSilently()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))
    } finally {
      setUpdatingUserId('')
    }
  }

  const isEmpty = Boolean(membersPage && membersPage.totalCount === 0 && !trimmedDebouncedMemberSearch)
  const hasMembers = Boolean(membersPage && membersPage.items.length > 0)
  const showsPagination = Boolean(!loadError && membersPage && membersPage.totalCount > 0)
  const availableUsers = availableUsersPage?.items ?? []
  const isSearchingAvailableUsers = trimmedDebouncedAvailableUserSearch.length >= 2
  const showMemberActions = canManageMembers && Boolean(projectId)
  const visibleMembers = membersPage?.items ?? []
  const hasVisibleMembers = visibleMembers.length > 0
  const isMemberSearchEmpty = Boolean(membersPage && trimmedDebouncedMemberSearch && membersPage.totalCount === 0)
  const isRefreshingMembers = isLoading && Boolean(membersPage)
  const selectedMember = visibleMembers.find(member => member.userId === selectedMemberId) ?? null
  const isMemberDrawerOpen = Boolean(selectedMember)

  useEffect(() => {
    memberActionDialogOpenRef.current = Boolean(pendingRemoval || pendingReactivation)
  }, [pendingReactivation, pendingRemoval])

  function selectMember(member: ProjectMember, triggerElement?: HTMLElement) {
    previouslyFocusedElementRef.current =
      triggerElement ??
      (document.activeElement instanceof HTMLElement ? document.activeElement : null)
    setSelectedMemberId(member.userId)
  }

  const closeMemberDrawer = useCallback(() => {
    setSelectedMemberId(null)
  }, [])

  function rememberMemberSearchScrollPosition() {
    if (pendingMemberSearchScrollYRef.current !== null) {
      return
    }

    pendingMemberSearchScrollYRef.current = window.scrollY
  }

  function rememberMemberResultsLayout() {
    const resultsRegion = memberResultsRegionRef.current

    if (resultsRegion && memberResultsMinHeight === null) {
      const resultsHeight = resultsRegion.getBoundingClientRect().height

      if (resultsHeight > 0) {
        setMemberResultsMinHeight(resultsHeight)
      }
    }

    rememberMemberSearchScrollPosition()
  }

  function restoreMemberSearchScrollPosition() {
    const scrollY = pendingMemberSearchScrollYRef.current

    if (scrollY === null) {
      return
    }

    pendingMemberSearchScrollYRef.current = null
    window.setTimeout(() => {
      document.documentElement.scrollTop = scrollY
      document.body.scrollTop = scrollY

      if (window.scrollY !== scrollY) {
        window.scrollTo({
          top: scrollY,
          behavior: 'auto',
        })
      }
    }, 0)
  }

  function focusFirstDialogControl(dialog: HTMLElement | null) {
    const firstFocusableElement = dialog?.querySelector<HTMLElement>(
      'button:not([disabled]), a[href], select:not([disabled]), textarea:not([disabled]), input:not([disabled]), [tabindex]:not([tabindex="-1"])',
    )

    ;(firstFocusableElement ?? dialog)?.focus()
  }

  function getDialogFocusableElements(dialog: HTMLElement | null) {
    if (!dialog) {
      return []
    }

    return Array.from(
      dialog.querySelectorAll<HTMLElement>(
        'button:not([disabled]), a[href], select:not([disabled]), textarea:not([disabled]), input:not([disabled]), [tabindex]:not([tabindex="-1"])',
      ),
    ).filter(element => !element.hasAttribute('disabled'))
  }

  function handleMemberConfirmationDialogKeyDown(
    event: ReactKeyboardEvent<HTMLDivElement>,
    dialog: HTMLElement | null,
    onCancel: () => void,
  ) {
    if (event.key === 'Escape') {
      event.preventDefault()
      onCancel()
      memberDrawerRef.current?.focus()
      return
    }

    if (event.key !== 'Tab') {
      return
    }

    const focusableElements = getDialogFocusableElements(dialog)
    if (focusableElements.length === 0) {
      event.preventDefault()
      dialog?.focus()
      return
    }

    const firstElement = focusableElements[0]
    const lastElement = focusableElements[focusableElements.length - 1]

    if (event.shiftKey && document.activeElement === firstElement) {
      event.preventDefault()
      lastElement.focus()
      return
    }

    if (!event.shiftKey && document.activeElement === lastElement) {
      event.preventDefault()
      firstElement.focus()
    }
  }

  useEffect(() => {
    if (!pendingRemoval) {
      return
    }

    focusFirstDialogControl(memberRemovalDialogRef.current)
  }, [pendingRemoval])

  useEffect(() => {
    if (!pendingReactivation) {
      return
    }

    focusFirstDialogControl(memberReactivationDialogRef.current)
  }, [pendingReactivation])

  useEffect(() => {
    restoreMemberSearchScrollPosition()
  }, [membersPage])

  useEffect(() => {
    if (isLoading || memberResultsMinHeight === null) {
      return undefined
    }

    const releaseMinHeightFrame = window.requestAnimationFrame(() => {
      restoreMemberSearchScrollPosition()
      setMemberResultsMinHeight(null)
    })

    return () => window.cancelAnimationFrame(releaseMinHeightFrame)
  }, [isLoading, memberResultsMinHeight])

  useEffect(() => {
    if (!isMemberDrawerOpen) {
      return undefined
    }

    const drawer = memberDrawerRef.current
    const getFocusableElements = () => {
      if (!drawer) {
        return []
      }

      return Array.from(
        drawer.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), select:not([disabled]), textarea:not([disabled]), input:not([disabled]), [tabindex]:not([tabindex="-1"])',
        ),
      ).filter(element => !element.hasAttribute('disabled'))
    }

    const focusTimer = window.setTimeout(() => {
      const firstFocusableElement = getFocusableElements()[0]
      ;(firstFocusableElement ?? drawer)?.focus()
    }, 0)

    function handleDrawerKeyDown(event: KeyboardEvent) {
      if (memberActionDialogOpenRef.current) {
        return
      }

      if (event.key === 'Escape') {
        event.preventDefault()
        closeMemberDrawer()
        return
      }

      if (event.key !== 'Tab') {
        return
      }

      const focusableElements = getFocusableElements()
      if (focusableElements.length === 0) {
        event.preventDefault()
        drawer?.focus()
        return
      }

      const firstElement = focusableElements[0]
      const lastElement = focusableElements[focusableElements.length - 1]

      if (event.shiftKey && document.activeElement === firstElement) {
        event.preventDefault()
        lastElement.focus()
        return
      }

      if (!event.shiftKey && document.activeElement === lastElement) {
        event.preventDefault()
        firstElement.focus()
      }
    }

    document.addEventListener('keydown', handleDrawerKeyDown)

    return () => {
      window.clearTimeout(focusTimer)
      document.removeEventListener('keydown', handleDrawerKeyDown)

      const previouslyFocusedElement = previouslyFocusedElementRef.current
      if (
        previouslyFocusedElement &&
        document.contains(previouslyFocusedElement)
      ) {
        previouslyFocusedElement.focus()
      }

      previouslyFocusedElementRef.current = null
    }
  }, [closeMemberDrawer, isMemberDrawerOpen, selectedMemberId])

  return (
    <section className="project-members-section" aria-labelledby="project-members-title">
      <div className="projects-header">
        <div>
          <h2 id="project-members-title">Members</h2>
          {showIntro ? (
            <p className="intro">People who currently belong to this project.</p>
          ) : null}
        </div>

      </div>

      {membersPage && (hasMembers || trimmedDebouncedMemberSearch || memberStatusFilter !== 'all') ? (
        <form
          className="member-management-panel member-list-filter-panel"
          role="search"
          aria-label="Current member search"
          onSubmit={(event) => {
            event.preventDefault()
          }}
        >
          <label className="form-field">
            Search users
            <input
              type="search"
              value={memberSearch}
              placeholder="Name, username, or email"
              onChange={(event) => {
                rememberMemberResultsLayout()
                setMemberSearch(event.target.value)
                setPageNumber(1)
              }}
            />
          </label>
          <label className="form-field">
            Status
            <select
              value={memberStatusFilter}
              onChange={(event) => {
                rememberMemberResultsLayout()
                setMemberStatusFilter(event.target.value as ProjectMemberStatusFilter)
                setPageNumber(1)
              }}
            >
              {MEMBER_STATUS_FILTER_OPTIONS.map(option => (
                <option key={option.value} value={option.value}>
                  {option.label}
                </option>
              ))}
            </select>
          </label>
        </form>
      ) : null}

      {showMemberActions && !isAddMemberModalOpen && memberActionNotifications.length > 0 ? (
        <div className="member-action-status-stack" aria-label="Member notifications">
          {memberActionNotifications.map(notification => (
            <p
              key={notification.id}
              className={[
                'form-success',
                'member-action-status',
                notification.isVisible ? 'is-visible' : '',
              ].filter(Boolean).join(' ')}
              role="status"
            >
              {notification.message}
            </p>
          ))}
        </div>
      ) : null}

      {showMemberActions && !isAddMemberModalOpen && actionError ? (
        <p className="form-error" role="alert">{actionError}</p>
      ) : null}

      <div
        ref={memberResultsRegionRef}
        className={[
          'member-results-region',
          isRefreshingMembers ? 'is-refreshing-members' : '',
        ].filter(Boolean).join(' ')}
        style={memberResultsMinHeight === null ? undefined : { minHeight: memberResultsMinHeight }}
        aria-busy={isRefreshingMembers}
      >
        {isLoading && !membersPage ? (
          <LoadingState title="Loading members" message="Getting the project member list." />
        ) : null}

        {!isLoading && loadError ? (
          <ErrorState
            title="Members unavailable"
            message={loadError}
            onRetry={() => void loadMembersPage()}
          />
        ) : null}

        {!isLoading && !loadError && isEmpty ? (
          <EmptyState
            title="No members yet"
            message="Members added to this project will appear here."
          />
        ) : null}

        {!isLoading && !loadError && isMemberSearchEmpty ? (
          <EmptyState
            title="No matching members"
            message="Try a different name, email, role, or status filter."
          />
        ) : null}

        {!loadError && membersPage && hasVisibleMembers ? (
          <ul className="member-list" aria-label="Project members">
            {visibleMembers.map(member => (
              <li
                key={member.userId}
                className={[
                  'member-list-item',
                  member.isActive ? 'is-active-member' : 'is-inactive-member',
                  selectedMemberId === member.userId ? 'member-list-item-selected' : '',
                ].filter(Boolean).join(' ')}
              >
                <button
                  type="button"
                  className="member-summary-button"
                  aria-pressed={selectedMemberId === member.userId}
                  onClick={(event) => selectMember(member, event.currentTarget)}
                >
                  <span className="member-profile">
                    <span className="member-avatar" aria-hidden="true">
                      {getMemberInitials(member)}
                    </span>
                    <span className="member-profile-main">
                      <strong className="member-name">{getMemberLabel(member)}</strong>
                      <span className="member-info-line">
                        <span className="member-meta-item member-email">
                          <EmailIcon />
                          <span title={member.email || undefined}>
                            {member.email ? getMemberEmailPreview(member.email) : 'No email set'}
                          </span>
                        </span>
                        {member.isActive ? (
                          <span className="member-meta-item">
                            <CalendarIcon />
                            Joined {formatJoinedAt(member.joinedAt)}
                          </span>
                        ) : null}
                        {!member.isActive && member.leftAt ? (
                          <span className="member-meta-item">
                            <ExitIcon />
                            Left {formatJoinedAt(member.leftAt)}
                          </span>
                        ) : null}
                      </span>
                    </span>
                  </span>
                </button>
                <div className="member-card-side">
                  <div className="member-card-badges">
                    <span className={`member-badge member-status-${member.isActive ? 'active' : 'inactive'}`}>
                      <span aria-hidden="true" />
                      {member.isActive ? 'Active' : 'Inactive'}
                    </span>
                    <span className={`member-badge member-role-${member.projectRole.toLowerCase()}`}>
                      {member.projectRole}
                    </span>
                  </div>
                  {showMemberActions && member.projectRole.toLowerCase() !== 'owner' ? (
                    <div className="member-item-actions">
                      {member.isActive ? (
                        <button
                          type="button"
                          className="member-action-icon-button member-action-icon-danger"
                          disabled={Boolean(updatingUserId)}
                          aria-label="Remove"
                          title="Remove member"
                          onClick={() => {
                            setActionError('')
                            setPendingRemoval(member)
                          }}
                        >
                          <RemoveMemberIcon />
                        </button>
                      ) : (
                        <button
                          type="button"
                          className="member-action-icon-button"
                          disabled={Boolean(updatingUserId)}
                          aria-label="Reactivate"
                          title={updatingUserId === member.userId ? 'Reactivating member' : 'Reactivate member'}
                          onClick={() => {
                            setActionError('')
                            setPendingReactivation(member)
                          }}
                        >
                          <ReactivateMemberIcon />
                        </button>
                      )}
                    </div>
                  ) : null}
                </div>
              </li>
            ))}
          </ul>
        ) : null}

        {showsPagination && membersPage ? (
          <nav className="pagination-controls" aria-label="Member pagination">
            <label className="pagination-page-size">
              Items per page
              <select
                value={pageSize}
                disabled={isLoading}
                onChange={(event) => {
                  rememberMemberResultsLayout()
                  setPageSize(Number(event.target.value))
                  setPageNumber(1)
                }}
              >
                {MEMBERS_PAGE_SIZE_OPTIONS.map(option => (
                  <option key={option} value={option}>
                    {option}
                  </option>
                ))}
              </select>
            </label>
            <div className="pagination-page-controls">
              <button
                type="button"
                disabled={membersPage.pageNumber <= 1 || isLoading}
                onClick={() => {
                  rememberMemberResultsLayout()
                  setPageNumber(currentPage => Math.max(1, currentPage - 1))
                }}
              >
                Previous
              </button>
              <span>{getPaginationLabel(membersPage)}</span>
              <button
                type="button"
                disabled={membersPage.pageNumber >= membersPage.totalPages || isLoading}
                onClick={() => {
                  rememberMemberResultsLayout()
                  setPageNumber(currentPage => currentPage + 1)
                }}
              >
                Next
              </button>
            </div>
          </nav>
        ) : null}
      </div>

      {selectedMember ? (
        <div
          className="project-drawer-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              closeMemberDrawer()
            }
          }}
        >
          <aside
            ref={memberDrawerRef}
            className="project-details-drawer"
            aria-labelledby="member-drawer-title"
            aria-modal="true"
            role="dialog"
            tabIndex={-1}
          >
            <div className="project-drawer-header">
              <div className="project-drawer-title-row member-drawer-title-row">
                <span className="member-avatar member-drawer-avatar" aria-hidden="true">
                  {getMemberInitials(selectedMember)}
                </span>
                <h2 id="member-drawer-title">{getMemberLabel(selectedMember)}</h2>
                <span className={`member-badge member-status-${selectedMember.isActive ? 'active' : 'inactive'}`}>
                  <span aria-hidden="true" />
                  {selectedMember.isActive ? 'Active' : 'Inactive'}
                </span>
                <button
                  type="button"
                  className="project-drawer-close"
                  aria-label="Close member details"
                  onClick={closeMemberDrawer}
                >
                  <svg
                    aria-hidden="true"
                    className="project-drawer-close-icon"
                    focusable="false"
                    viewBox="0 0 24 24"
                  >
                    <path d="M18 6 6 18" />
                    <path d="m6 6 12 12" />
                  </svg>
                </button>
              </div>
            </div>

            <div className="project-drawer-content">
              <dl className="project-drawer-facts project-drawer-card" aria-label="Member facts">
                <div>
                  <dt>
                    <EmailIcon />
                    <span>Email</span>
                  </dt>
                  <dd>{selectedMember.email || 'No email set'}</dd>
                </div>
                <div>
                  <dt>
                    <UserIcon />
                    <span>Username</span>
                  </dt>
                  <dd>{selectedMember.userName || 'Not set'}</dd>
                </div>
                <div>
                  <dt>
                    <RoleIcon />
                    <span>Role</span>
                  </dt>
                  <dd>{selectedMember.projectRole}</dd>
                </div>
                <div>
                  <dt>
                    <StatusIcon />
                    <span>Status</span>
                  </dt>
                  <dd>{selectedMember.isActive ? 'Active' : 'Inactive'}</dd>
                </div>
                <div>
                  <dt>
                    <CalendarIcon />
                    <span>Joined</span>
                  </dt>
                  <dd>{formatJoinedAt(selectedMember.joinedAt)}</dd>
                </div>
                <div>
                  <dt>
                    <ExitIcon />
                    <span>Left</span>
                  </dt>
                  <dd>{selectedMember.leftAt ? formatJoinedAt(selectedMember.leftAt) : 'Still a member'}</dd>
                </div>
              </dl>
              {showMemberActions && selectedMember.projectRole.toLowerCase() !== 'owner' ? (
                <div className="member-drawer-actions">
                  {selectedMember.isActive ? (
                    <button
                      type="button"
                      className="danger-button"
                      disabled={Boolean(updatingUserId)}
                      onClick={() => {
                        setActionError('')
                        setPendingRemoval(selectedMember)
                      }}
                    >
                      Remove
                    </button>
                  ) : (
                    <button
                      type="button"
                      className="primary-action-button"
                      disabled={Boolean(updatingUserId)}
                      onClick={() => {
                        setActionError('')
                        setPendingReactivation(selectedMember)
                      }}
                    >
                      {updatingUserId === selectedMember.userId ? 'Reactivating...' : 'Reactivate'}
                    </button>
                  )}
                </div>
              ) : null}
            </div>
          </aside>
        </div>
      ) : null}

      {isAddMemberModalOpen ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="create-project-modal add-member-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="add-member-modal-title"
          >
            <div className="modal-header">
              <div>
                <p className="eyebrow">Project membership</p>
                <h2 id="add-member-modal-title">Add member</h2>
              </div>
            </div>

            <form
              className="member-management-panel"
              role="search"
              aria-label="Available user search"
              onSubmit={(event) => {
                event.preventDefault()
              }}
            >
              <label className="form-field">
                Find users to add
                <input
                  type="search"
                  value={availableUserSearch}
                  placeholder="Name, username, or email"
                  onChange={(event) => {
                    const nextSearch = event.target.value
                    setAvailableUserSearch(nextSearch)
                    setActionError('')
                    setActionStatus('')
                    setBulkAddResults([])

                    if (nextSearch.trim().length < 2) {
                      resetAvailableUsers()
                    }
                  }}
                />
              </label>
            </form>

            {trimmedAvailableUserSearch.length > 0 && trimmedAvailableUserSearch.length < 2 ? (
              <p className="member-action-hint">Enter at least 2 characters to search.</p>
            ) : null}

            {actionError ? (
              <p className="form-error" role="alert">{actionError}</p>
            ) : null}

            {actionStatus ? (
              <p className="form-success" role="status">{actionStatus}</p>
            ) : null}

            {isSearchingAvailableUsers && availableUsersError ? (
              <p className="form-error" role="alert">{availableUsersError}</p>
            ) : null}

            {isSearchingAvailableUsers && !availableUsersError && availableUsers.length > 0 ? (
              <>
                <ul className="available-user-list" aria-label="Available users">
                  {availableUsers.map(user => {
                    const isStaged = stagedAvailableUsers.some(stagedUser => stagedUser.userId === user.userId)

                    return (
                      <li key={user.userId} className="available-user-list-item">
                        <div className="available-user-option">
                          <span>
                            <strong>{getAvailableUserLabel(user)}</strong>
                            <span>{user.email || user.userName}</span>
                          </span>
                          <button
                            type="button"
                            className="add-member-icon-button"
                            aria-label={`Add ${getAvailableUserLabel(user)} to pending members`}
                            title="Add to pending members"
                            disabled={Boolean(updatingUserId) || isStaged}
                            onClick={() => {
                              setActionError('')
                              setActionStatus('')
                              setBulkAddResults([])
                              setStagedAvailableUsers(currentUsers => (
                                currentUsers.some(currentUser => currentUser.userId === user.userId)
                                  ? currentUsers
                                  : [...currentUsers, user]
                              ))
                            }}
                          >
                            +
                          </button>
                        </div>
                      </li>
                    )
                  })}
                </ul>
              </>
            ) : null}

            {stagedAvailableUsers.length > 0 ? (
              <section className="member-staged-panel" aria-labelledby="pending-members-title">
                <div className="member-staged-header">
                  <h3 id="pending-members-title">Pending members</h3>
                  <p className="member-action-hint">
                    {stagedAvailableUsers.length} pending
                  </p>
                </div>
                <ul className="member-staged-list" aria-label="Pending members to add">
                  {stagedAvailableUsers.map(user => {
                    const addResult = bulkAddResults.find(result => result.userId === user.userId)

                    return (
                      <li
                        key={user.userId}
                        className={addResult ? 'member-staged-list-item has-member-staged-error' : 'member-staged-list-item'}
                      >
                        <span>
                          {addResult ? (
                            <span className="member-staged-error">
                              <span aria-hidden="true">!</span>
                              {toReadableBulkAddStatus(addResult.status)}
                            </span>
                          ) : null}
                          <strong>{getAvailableUserLabel(user)}</strong>
                          <span>{user.email || user.userName}</span>
                        </span>
                        <div className="member-staged-actions">
                          {addResult?.status === 'ReactivateRequired' ? (
                            <button
                              type="button"
                              className="member-staged-reactivate-button"
                              disabled={Boolean(updatingUserId)}
                              onClick={() => void handleReactivatePendingMember(user)}
                            >
                              {updatingUserId === user.userId ? 'Reactivating...' : 'Reactivate'}
                            </button>
                          ) : null}
                          <button
                            type="button"
                            className="add-member-icon-button"
                            aria-label={`Remove ${getAvailableUserLabel(user)} from pending members`}
                            title="Remove from pending members"
                            disabled={Boolean(updatingUserId)}
                            onClick={() => {
                              setActionError('')
                              setBulkAddResults(currentResults => (
                                currentResults.filter(result => result.userId !== user.userId)
                              ))
                              setStagedAvailableUsers(currentUsers => (
                                currentUsers.filter(currentUser => currentUser.userId !== user.userId)
                              ))
                            }}
                          >
                            -
                          </button>
                        </div>
                      </li>
                    )
                  })}
                </ul>
              </section>
            ) : null}

            {isSearchingAvailableUsers && !isLoadingAvailableUsers && !availableUsersError && availableUsersPage && availableUsers.length === 0 ? (
              <p className="member-action-hint">No available users match that search.</p>
            ) : null}

            <div className="modal-actions add-member-modal-actions">
              <button
                type="button"
                className="primary-action-button"
                disabled={Boolean(updatingUserId) || stagedAvailableUsers.length === 0}
                onClick={() => void handleAddSelectedMembers()}
              >
                {updatingUserId === 'bulk-add'
                  ? 'Adding...'
                  : `Confirm add (${stagedAvailableUsers.length})`}
              </button>
              <button
                type="button"
                className="secondary-button"
                disabled={Boolean(updatingUserId)}
                onClick={() => {
                  setIsAddMemberModalOpen(false)
                  setAvailableUserSearch('')
                  setActionError('')
                  setActionStatus('')
                  setBulkAddResults([])
                  setStagedAvailableUsers([])
                  resetAvailableUsers()
                }}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {pendingReactivation ? (
        <div className="modal-backdrop" role="presentation">
          <div
            ref={memberReactivationDialogRef}
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="member-reactivation-confirmation-title"
            aria-describedby="member-reactivation-confirmation-message"
            onKeyDown={(event) => handleMemberConfirmationDialogKeyDown(
              event,
              memberReactivationDialogRef.current,
              () => setPendingReactivation(null),
            )}
            tabIndex={-1}
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="member-reactivation-confirmation-title">Reactivate member</h2>
            <p id="member-reactivation-confirmation-message">
              Reactivate {getMemberLabel(pendingReactivation)} for this project?
            </p>
            {actionError ? (
              <p className="profile-conflict-error" role="alert">
                {actionError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                className="secondary-button"
                disabled={Boolean(updatingUserId)}
                onClick={() => setPendingReactivation(null)}
              >
                Cancel
              </button>
              <button
                type="button"
                className="primary-action-button"
                disabled={Boolean(updatingUserId)}
                onClick={() => void handleReactivateMember(pendingReactivation)}
              >
                {updatingUserId === pendingReactivation.userId ? 'Reactivating...' : 'Reactivate'}
              </button>
            </div>
          </div>
        </div>
      ) : null}

      {pendingRemoval ? (
        <div className="modal-backdrop" role="presentation">
          <div
            ref={memberRemovalDialogRef}
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="member-action-confirmation-title"
            aria-describedby="member-action-confirmation-message"
            onKeyDown={(event) => handleMemberConfirmationDialogKeyDown(
              event,
              memberRemovalDialogRef.current,
              () => setPendingRemoval(null),
            )}
            tabIndex={-1}
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="member-action-confirmation-title">Remove member</h2>
            <p id="member-action-confirmation-message">
              Remove {getMemberLabel(pendingRemoval)} from this project?
            </p>
            {actionError ? (
              <p className="profile-conflict-error" role="alert">
                {actionError}
              </p>
            ) : null}
            <div className="modal-actions">
              <button
                type="button"
                className="secondary-button"
                disabled={Boolean(updatingUserId)}
                onClick={() => setPendingRemoval(null)}
              >
                Cancel
              </button>
              <button
                type="button"
                className="danger-button"
                disabled={Boolean(updatingUserId)}
                onClick={() => void handleRemoveMember(pendingRemoval)}
              >
                {updatingUserId === pendingRemoval.userId ? 'Removing...' : 'Remove'}
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </section>
  )
})
