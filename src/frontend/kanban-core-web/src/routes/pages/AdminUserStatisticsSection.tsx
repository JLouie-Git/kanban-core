import { useCallback, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { getAdminUserStatistics, type AdminUserStatistics } from '../../admin/adminUsersApi'
import { ErrorState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'

const userStatisticsCards = [
  { count: 'totalUsers', label: 'Total Users', to: '/administration/users' },
  { count: 'activeUsers', label: 'Active Users', to: '/administration/users?status=active' },
  { count: 'deactivatedUsers', label: 'Deactivated Users', to: '/administration/users?status=inactive' },
] as const satisfies ReadonlyArray<{ count: keyof AdminUserStatistics; label: string; to: string }>

export function AdminUserStatisticsSection() {
  const [failure, setFailure] = useState('')
  const retryButtonRef = useRef<HTMLButtonElement>(null)
  const shouldRestoreRetryFocus = useRef(false)

  // Keep the error and its focused retry button visible while the request is pending.
  const handleError = useCallback((error: unknown) => {
    const accessDenied = error instanceof ApiError && (error.status === 401 || error.status === 403)
    setFailure(accessDenied
      ? 'You do not have permission to view user statistics.'
      : 'Unable to load user statistics. Please try again.')
  }, [])
  const handleSuccess = useCallback(() => {
    // Check focus before the successful response replaces the retry button.
    shouldRestoreRetryFocus.current = retryButtonRef.current === document.activeElement
  }, [])
  const focusTotalUsersAfterRetry = useCallback((link: HTMLAnchorElement | null) => {
    if (!link || !shouldRestoreRetryFocus.current) {
      return
    }

    shouldRestoreRetryFocus.current = false
    if (document.activeElement === document.body) {
      link.focus()
    }
  }, [])
  const { data, isLoading, reload } = useRequestQuery({
    clearDataOnLoad: true,
    load: getAdminUserStatistics,
    onError: handleError,
    onSuccess: handleSuccess,
  })

  return (
    <section className="state-panel admin-user-statistics" aria-labelledby="admin-user-statistics-title">
      <h2 id="admin-user-statistics-title">User Statistics</h2>
      {!data && failure ? (
        <ErrorState
          title="User statistics unavailable"
          message={failure}
          action={(
            <>
              <button
                ref={retryButtonRef}
                type="button"
                aria-disabled={isLoading}
                onClick={() => {
                  if (!isLoading) {
                    void reload()
                  }
                }}
              >
                Try again
              </button>
              {isLoading ? <span role="status">Retrying…</span> : null}
            </>
          )}
        />
      ) : (
        <div className="admin-user-statistics-cards">
          {data ? userStatisticsCards.map(({ count, label, to }) => {
            const formattedCount = data[count].toLocaleString()

            return (
              <Link
                key={count}
                ref={count === 'totalUsers' ? focusTotalUsersAfterRetry : undefined}
                className="admin-user-statistics-card"
                to={to}
                aria-label={`${label} ${formattedCount}`}
              >
                <span>{label}</span>
                <strong>{formattedCount}</strong>
              </Link>
            )
          }) : (
            <>
              <span className="sr-only" role="status">Loading user statistics</span>
              {userStatisticsCards.map(({ count, label }) => (
                <div key={count} className="admin-user-statistics-card" aria-hidden="true">
                  <span>{label}</span>
                  <span className="admin-user-statistics-placeholder" />
                </div>
              ))}
            </>
          )}
        </div>
      )}
    </section>
  )
}
