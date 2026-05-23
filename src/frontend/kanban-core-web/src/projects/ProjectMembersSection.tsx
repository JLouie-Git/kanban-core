import { useCallback, useState } from 'react'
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
  type ProjectMembersPage,
} from './projectMembersApi'

const MEMBERS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const
const AVAILABLE_USERS_PAGE_SIZE = 8
const SEARCH_DEBOUNCE_MS = 350

type ProjectMembersSectionProps = {
  projectId: string | undefined
  canManageMembers?: boolean
  showIntro?: boolean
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

function getMemberLabel(member: ProjectMember) {
  return (
    member.displayName?.trim() ||
    member.userName.trim() ||
    member.email.trim() ||
    member.userId
  )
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
    case 'AdminNotAllowed':
      return 'Admin users cannot be added'
    case 'Conflict':
      return 'Membership conflict'
    case 'Added':
    default:
      return 'Added'
  }
}

export function ProjectMembersSection({
  canManageMembers = true,
  projectId,
  showIntro = false,
}: ProjectMembersSectionProps) {
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [memberSearch, setMemberSearch] = useState('')
  const [availableUserSearch, setAvailableUserSearch] = useState('')
  const [actionError, setActionError] = useState('')
  const [actionStatus, setActionStatus] = useState('')
  const [bulkAddResults, setBulkAddResults] = useState<AddProjectMemberResult[]>([])
  const [isAddMemberModalOpen, setIsAddMemberModalOpen] = useState(false)
  const [pendingRemoval, setPendingRemoval] = useState<ProjectMember | null>(null)
  const [stagedAvailableUsers, setStagedAvailableUsers] = useState<AvailableProjectUser[]>([])
  const [updatingUserId, setUpdatingUserId] = useState('')
  const debouncedMemberSearch = useDebouncedValue(memberSearch.trim(), SEARCH_DEBOUNCE_MS)
  const debouncedAvailableUserSearch = useDebouncedValue(availableUserSearch.trim(), SEARCH_DEBOUNCE_MS)
  const trimmedDebouncedMemberSearch = debouncedMemberSearch.trim()
  const trimmedAvailableUserSearch = availableUserSearch.trim()
  const trimmedDebouncedAvailableUserSearch = debouncedAvailableUserSearch.trim()

  const loadMembers = useCallback(async () => {
    if (!projectId) {
      throw new Error('Project id is missing.')
    }

    return getProjectMembers(projectId, pageNumber, pageSize, trimmedDebouncedMemberSearch)
  }, [pageNumber, pageSize, projectId, trimmedDebouncedMemberSearch])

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
  } = useRequestQuery<ProjectMembersPage>({
    clearDataOnLoad: true,
    enabled: Boolean(projectId),
    getErrorMessage: toReadableMembersError,
    load: loadMembers,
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

  async function refreshMemberData() {
    await loadMembersPage()

    if (isAddMemberModalOpen && canManageMembers && trimmedDebouncedAvailableUserSearch.length >= 2) {
      await loadAvailableUsersPage()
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
        setActionStatus(`${addedResults.length} member${addedResults.length === 1 ? '' : 's'} added to the project.`)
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
    setActionStatus('')
    setUpdatingUserId(member.userId)

    try {
      await reactivateProjectMember(projectId, member.userId)
      setActionStatus(`${getMemberLabel(member)} reactivated.`)
      setPendingRemoval(null)
      await refreshMemberData()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))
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
    setActionStatus('')
    setUpdatingUserId(member.userId)

    try {
      await removeProjectMember(projectId, member.userId)
      setActionStatus(`${getMemberLabel(member)} removed from the project.`)
      setPendingRemoval(null)
      await refreshMemberData()
    } catch (error) {
      setActionError(toReadableMemberMutationError(error))
    } finally {
      setUpdatingUserId('')
    }
  }

  const isEmpty = Boolean(membersPage && membersPage.totalCount === 0 && !trimmedDebouncedMemberSearch)
  const hasMembers = Boolean(membersPage && membersPage.items.length > 0)
  const showsPagination = Boolean(!isLoading && !loadError && membersPage && membersPage.totalCount > 0)
  const availableUsers = availableUsersPage?.items ?? []
  const isSearchingAvailableUsers = trimmedDebouncedAvailableUserSearch.length >= 2
  const showMemberActions = canManageMembers && Boolean(projectId)
  const visibleMembers = membersPage?.items ?? []
  const hasVisibleMembers = visibleMembers.length > 0
  const isMemberSearchEmpty = Boolean(membersPage && trimmedDebouncedMemberSearch && membersPage.totalCount === 0)

  return (
    <section className="project-members-section" aria-labelledby="project-members-title">
      <div className="projects-header">
        <div>
          <h2 id="project-members-title">Members</h2>
          {showIntro ? (
            <p className="intro">People who currently belong to this project.</p>
          ) : null}
        </div>

        {membersPage ? (
          <p className="projects-pagination-summary" aria-live="polite">
            {getPaginationLabel(membersPage)}
          </p>
        ) : null}

        {showMemberActions ? (
          <button
            type="button"
            className="primary-action-button"
            onClick={() => {
              setActionError('')
              setActionStatus('')
              setBulkAddResults([])
              setStagedAvailableUsers([])
              setIsAddMemberModalOpen(true)
            }}
          >
            Add member
          </button>
        ) : null}
      </div>

      {membersPage && (hasMembers || trimmedDebouncedMemberSearch) ? (
        <form
          className="member-management-panel"
          role="search"
          aria-label="Current member search"
          onSubmit={(event) => {
            event.preventDefault()
          }}
        >
          <label className="form-field">
            Search current members
            <input
              type="search"
              value={memberSearch}
              placeholder="Name, email, role, or status"
              onChange={(event) => {
                setMemberSearch(event.target.value)
                setPageNumber(1)
              }}
            />
          </label>
        </form>
      ) : null}

      {showMemberActions && !isAddMemberModalOpen && actionStatus ? (
        <p className="form-success" role="status">{actionStatus}</p>
      ) : null}

      {showMemberActions && !isAddMemberModalOpen && actionError ? (
        <p className="form-error" role="alert">{actionError}</p>
      ) : null}

      {isLoading ? (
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
          message="Try a different name, email, role, or status."
        />
      ) : null}

      {!isLoading && !loadError && membersPage && hasVisibleMembers ? (
        <ul className="member-list" aria-label="Project members">
          {visibleMembers.map(member => (
            <li
              key={member.userId}
              className={`member-list-item ${member.isActive ? 'is-active-member' : 'is-inactive-member'}`}
            >
              <div className="member-profile">
                <div className="member-avatar" aria-hidden="true">
                  {getMemberInitials(member)}
                </div>
                <div className="member-profile-main">
                  <strong className="member-name">{getMemberLabel(member)}</strong>
                  <div className="member-info-line">
                    <span className="member-meta-item member-email">
                      <EmailIcon />
                      {member.email || 'No email set'}
                    </span>
                    <span className="member-meta-item">
                      <CalendarIcon />
                      Joined {formatJoinedAt(member.joinedAt)}
                    </span>
                    {member.leftAt ? (
                      <>
                        <span className="member-meta-dot" aria-hidden="true" />
                        <span className="member-meta-item">
                          <ExitIcon />
                          Left {formatJoinedAt(member.leftAt)}
                        </span>
                      </>
                    ) : null}
                    <span className={`member-badge member-status-${member.isActive ? 'active' : 'inactive'}`}>
                      <span aria-hidden="true" />
                      {member.isActive ? 'Active' : 'Inactive'}
                    </span>
                    <span className={`member-badge member-role-${member.projectRole.toLowerCase()}`}>
                      {member.projectRole}
                    </span>
                  </div>
                </div>
              </div>
              {showMemberActions && member.projectRole.toLowerCase() !== 'owner' ? (
                <div className="member-item-actions">
                  {member.isActive ? (
                    <button
                      type="button"
                      className="danger-button"
                      disabled={Boolean(updatingUserId)}
                      onClick={() => {
                        setActionError('')
                        setActionStatus('')
                        setPendingRemoval(member)
                      }}
                    >
                      Remove
                    </button>
                  ) : (
                    <button
                      type="button"
                      className="primary-action-button"
                      disabled={Boolean(updatingUserId)}
                      onClick={() => void handleReactivateMember(member)}
                    >
                      {updatingUserId === member.userId ? 'Reactivating...' : 'Reactivate'}
                    </button>
                  )}
                </div>
              ) : null}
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
              onClick={() => setPageNumber(currentPage => Math.max(1, currentPage - 1))}
            >
              Previous
            </button>
            <span>{getPaginationLabel(membersPage)}</span>
            <button
              type="button"
              disabled={membersPage.pageNumber >= membersPage.totalPages || isLoading}
              onClick={() => setPageNumber(currentPage => currentPage + 1)}
            >
              Next
            </button>
          </div>
        </nav>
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

      {pendingRemoval ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="member-action-confirmation-title"
            aria-describedby="member-action-confirmation-message"
          >
            <p className="eyebrow">Confirm action</p>
            <h2 id="member-action-confirmation-title">Remove member</h2>
            <p id="member-action-confirmation-message">
              Remove {getMemberLabel(pendingRemoval)} from this project?
            </p>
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
}
