import { useCallback, useEffect, useRef, useState } from 'react'
import { EmptyState, ErrorState, LoadingState } from '../components/StateComponents'
import { ApiError } from '../lib/api'
import {
  getProjectMembers,
  type ProjectMember,
  type ProjectMembersPage,
} from './projectMembersApi'

const MEMBERS_PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const

type ProjectMembersSectionProps = {
  projectId: string | undefined
  showIntro?: boolean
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

function getMemberLabel(member: ProjectMember) {
  return (
    member.displayName?.trim() ||
    member.userName.trim() ||
    member.email.trim() ||
    member.userId
  )
}

function formatJoinedAt(value: string) {
  return new Date(value).toLocaleDateString()
}

function getPaginationLabel(membersPage: ProjectMembersPage) {
  if (membersPage.totalCount === 0) {
    return 'No members'
  }

  return `Page ${membersPage.pageNumber} of ${membersPage.totalPages} - ${membersPage.totalCount} member${membersPage.totalCount === 1 ? '' : 's'}`
}

export function ProjectMembersSection({
  projectId,
  showIntro = false,
}: ProjectMembersSectionProps) {
  const [membersPage, setMembersPage] = useState<ProjectMembersPage | null>(null)
  const [pageNumber, setPageNumber] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [loadError, setLoadError] = useState('')
  const [isLoading, setIsLoading] = useState(Boolean(projectId))
  const requestVersion = useRef(0)

  const loadMembers = useCallback(async () => {
    if (!projectId) {
      setMembersPage(null)
      setLoadError('Project id is missing.')
      setIsLoading(false)
      return
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    setIsLoading(true)
    setLoadError('')

    try {
      const nextMembersPage = await getProjectMembers(projectId, pageNumber, pageSize)

      if (requestVersion.current === currentRequestVersion) {
        setMembersPage(nextMembersPage)
      }
    } catch (error) {
      if (requestVersion.current === currentRequestVersion) {
        setMembersPage(null)
        setLoadError(toReadableMembersError(error))
      }
    } finally {
      if (requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [pageNumber, pageSize, projectId])

  useEffect(() => {
    let isCurrent = true

    async function loadMembersAfterEffect() {
      await Promise.resolve()

      if (isCurrent) {
        await loadMembers()
      }
    }

    void loadMembersAfterEffect()

    return () => {
      isCurrent = false
      requestVersion.current += 1
    }
  }, [loadMembers])

  const isEmpty = Boolean(membersPage && membersPage.totalCount === 0)
  const hasMembers = Boolean(membersPage && membersPage.items.length > 0)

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
      </div>

      {isLoading ? (
        <LoadingState title="Loading members" message="Getting the project member list." />
      ) : null}

      {!isLoading && loadError ? (
        <ErrorState
          title="Members unavailable"
          message={loadError}
          onRetry={() => void loadMembers()}
        />
      ) : null}

      {!isLoading && !loadError && isEmpty ? (
        <EmptyState
          title="No members yet"
          message="Members added to this project will appear here."
        />
      ) : null}

      {!isLoading && !loadError && membersPage && hasMembers ? (
        <ul className="member-list" aria-label="Project members">
          {membersPage.items.map(member => (
            <li key={member.userId} className="member-list-item">
              <div className="member-main">
                <div className="member-field">
                  <span>Display name</span>
                  <strong>{getMemberLabel(member)}</strong>
                </div>
                <div className="member-field">
                  <span>Email</span>
                  <strong>{member.email || 'Not set'}</strong>
                </div>
                <div className="member-field">
                  <span>Joined</span>
                  <strong>{formatJoinedAt(member.joinedAt)}</strong>
                </div>
                <div className="member-field">
                  <span>Left</span>
                  <strong>{member.leftAt ? formatJoinedAt(member.leftAt) : '-'}</strong>
                </div>
                <div className="member-field">
                  <span>Role</span>
                  <strong>{member.projectRole}</strong>
                </div>
                <div className="member-field">
                  <span>Status</span>
                  <strong>{member.isActive ? 'Active' : 'Inactive'}</strong>
                </div>
              </div>
            </li>
          ))}
        </ul>
      ) : null}

      {!isLoading && !loadError && membersPage && membersPage.totalCount > 0 ? (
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
        </nav>
      ) : null}
    </section>
  )
}
