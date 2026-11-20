import { useCallback, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { LoadingIndicator } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { DashboardSectionError } from './DashboardSectionError'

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
  const headingRef = useRef<HTMLHeadingElement>(null)
  const shouldRestoreRetryFocus = useRef(false)

  const handleError = useCallback((error: unknown) => {
    const accessDenied = error instanceof ApiError && (error.status === 401 || error.status === 403)
    setFailure(accessDenied
      ? `You do not have permission to view ${statisticsLabel}.`
      : `Unable to load ${statisticsLabel}. Please try again.`)
  }, [statisticsLabel])
  const handleSuccess = useCallback(() => {
    shouldRestoreRetryFocus.current = headingRef.current === document.activeElement
    setFailure('')
  }, [])
  const focusFirstCardAfterRetry = useCallback((link: HTMLAnchorElement | null) => {
    if (!link || !shouldRestoreRetryFocus.current) {
      return
    }

    shouldRestoreRetryFocus.current = false
    if (document.activeElement === headingRef.current) {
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
      <div className="loading-title-row">
        <h2 id={titleId} ref={headingRef} className="admin-dashboard-section-heading" tabIndex={-1}>{subject} Statistics</h2>
        <LoadingIndicator active={isLoading} announce={!failure} label={`Loading ${statisticsLabel}`} />
      </div>
      <div className="admin-statistics-content">
        {!data && failure ? (
          <DashboardSectionError
            title={`${subject} statistics unavailable`}
            message={failure}
            headingRef={headingRef}
            isRetrying={isLoading}
            onRetry={reload}
          />
        ) : null}
        {data || !failure || isLoading ? (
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
                {cards.map(({ count, label }) => (
                  <div key={count} className="admin-statistics-card" aria-hidden="true">
                    <span>{label}</span>
                    <span className="admin-statistics-placeholder" />
                  </div>
                ))}
              </>
            )}
          </div>
        ) : null}
      </div>
    </section>
  )
}
