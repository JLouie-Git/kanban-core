import { useCallback, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { ErrorState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'

export type AdminStatisticsCard<TCount extends string> = {
  count: TCount
  label: string
  to: string
}

type AdminStatisticsSectionProps<TCount extends string> = {
  subject: 'User' | 'Project'
  cards: readonly AdminStatisticsCard<TCount>[]
  load: () => Promise<Record<TCount, number>>
}

export function AdminStatisticsSection<TCount extends string>({
  subject,
  cards,
  load,
}: AdminStatisticsSectionProps<TCount>) {
  const statisticsLabel = `${subject.toLowerCase()} statistics`
  const titleId = `admin-${subject.toLowerCase()}-statistics-title`
  const [failure, setFailure] = useState('')
  const retryButtonRef = useRef<HTMLButtonElement>(null)
  const shouldRestoreRetryFocus = useRef(false)

  // Keep the error and its focused retry button visible while the request is pending.
  const handleError = useCallback((error: unknown) => {
    const accessDenied = error instanceof ApiError && (error.status === 401 || error.status === 403)
    setFailure(accessDenied
      ? `You do not have permission to view ${statisticsLabel}.`
      : `Unable to load ${statisticsLabel}. Please try again.`)
  }, [statisticsLabel])
  const handleSuccess = useCallback(() => {
    // Check focus before the successful response replaces the retry button.
    shouldRestoreRetryFocus.current = retryButtonRef.current === document.activeElement
  }, [])
  const focusFirstCardAfterRetry = useCallback((link: HTMLAnchorElement | null) => {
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
    load,
    onError: handleError,
    onSuccess: handleSuccess,
  })

  return (
    <section className="state-panel admin-statistics" aria-labelledby={titleId}>
      <h2 id={titleId}>{subject} Statistics</h2>
      {!data && failure ? (
        <ErrorState
          title={`${subject} statistics unavailable`}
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
        <div className="admin-statistics-cards">
          {data ? cards.map(({ count, label, to }, index) => {
            const formattedCount = data[count].toLocaleString()

            return (
              <Link
                key={count}
                ref={index === 0 ? focusFirstCardAfterRetry : undefined}
                className="admin-statistics-card"
                to={to}
                aria-label={`${label} ${formattedCount}`}
              >
                <span>{label}</span>
                <strong>{formattedCount}</strong>
              </Link>
            )
          }) : (
            <>
              <span className="sr-only" role="status">Loading {statisticsLabel}</span>
              {cards.map(({ count, label }) => (
                <div key={count} className="admin-statistics-card" aria-hidden="true">
                  <span>{label}</span>
                  <span className="admin-statistics-placeholder" />
                </div>
              ))}
            </>
          )}
        </div>
      )}
    </section>
  )
}
