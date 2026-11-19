import { useCallback, useId, useRef, useState, type RefObject } from 'react'
import type { TimelineData, TimelineRange } from '../../lib/timeline'
import { DrawerReturnAction } from '../../components/DrawerActions'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { DashboardSectionError } from './DashboardSectionError'

type HistoryLabels = {
  title: string
  history: string
  data: string
  table: string
  singularCount: string
  countColumn: string
}

const rangeLabels = {
  Last30Days: 'Last 30 Days',
  CurrentYear: 'Current Year',
  Past5Years: 'Past 5 Years',
} satisfies Record<TimelineRange, string>

const periodFormats: Record<TimelineRange, Intl.DateTimeFormatOptions> = {
  Last30Days: { month: 'short', day: 'numeric', year: 'numeric' },
  CurrentYear: { month: 'long', year: 'numeric' },
  Past5Years: { year: 'numeric' },
}

const axisFormats: Record<TimelineRange, Intl.DateTimeFormatOptions> = {
  Last30Days: { month: 'short', day: 'numeric' },
  CurrentYear: { month: 'short' },
  Past5Years: { year: 'numeric' },
}

function HistoryChart({ range, periods, labels, drawerRef }: TimelineData & {
  labels: HistoryLabels
  drawerRef: RefObject<HTMLDialogElement | null>
}) {
  const drawerTitleId = useId()
  const formatPeriod = new Intl.DateTimeFormat(undefined, { ...periodFormats[range], timeZone: 'UTC' })
  const formatAxis = new Intl.DateTimeFormat(undefined, { ...axisFormats[range], timeZone: 'UTC' })
  const formatCount = new Intl.NumberFormat()
  const formatTick = new Intl.NumberFormat(undefined, { notation: 'compact' })

  const plot = { left: 44, right: 408, top: 12, bottom: 146 }
  const maxCount = Math.max(...periods.map(({ count }) => count))
  const tickStep = Math.max(1, Math.ceil(maxCount / 4))
  const tickCount = Math.max(1, Math.ceil(maxCount / tickStep))
  const maxTick = tickStep * tickCount
  const xStep = (plot.right - plot.left) / Math.max(1, periods.length - 1)
  const axisLabelInterval = { Last30Days: 7, CurrentYear: 3, Past5Years: 1 }[range]

  const points = periods.map(({ periodStart, count }, index) => {
    const date = new Date(`${periodStart}T00:00:00Z`)
    const formattedCount = formatCount.format(count)
    return {
      periodStart,
      label: formatPeriod.format(date),
      axisLabel: formatAxis.format(date),
      count: formattedCount,
      tooltip: `${formattedCount} ${count === 1 ? labels.singularCount : labels.countColumn.toLowerCase()}`,
      x: plot.left + index * xStep,
      y: plot.bottom - (count / maxTick) * (plot.bottom - plot.top),
    }
  })

  return (
    <>
      <svg className="admin-history-plot" viewBox="0 0 436 176" aria-hidden="true">
        {Array.from({ length: tickCount + 1 }, (_, index) => {
          const y = plot.bottom - (index / tickCount) * (plot.bottom - plot.top)
          return (
            <g key={index}>
              <line x1={plot.left} x2={plot.right} y1={y} y2={y} />
              <text x={plot.left - 8} y={y} textAnchor="end" dominantBaseline="middle">
                {formatTick.format(index * tickStep)}
              </text>
            </g>
          )
        })}
        <polyline points={points.map(({ x, y }) => `${x},${y}`).join(' ')} />
        {points.map(({ periodStart, label, axisLabel, tooltip, x, y }, index) => {
          const hitStart = Math.max(plot.left - 6, x - xStep / 2)
          const hitEnd = Math.min(plot.right + 6, x + xStep / 2)

          return (
            <g key={periodStart} className="admin-history-point">
              <circle cx={x} cy={y} r={2.5} />
              {index % axisLabelInterval === 0 ? (
                <text x={x} y={plot.bottom + 20} textAnchor="middle">{axisLabel}</text>
              ) : null}
              <rect
                x={hitStart}
                y={plot.top - 6}
                width={hitEnd - hitStart}
                height={plot.bottom - plot.top + 12}
                fill="transparent"
              >
                <title>{`${label} · ${tooltip}`}</title>
              </rect>
            </g>
          )
        })}
      </svg>
      <dialog
        ref={drawerRef}
        className="project-details-drawer board-details-drawer admin-history-drawer"
        aria-labelledby={drawerTitleId}
      >
        <header className="project-drawer-header">
          <div className="project-drawer-title-row">
            <h2 id={drawerTitleId}>{labels.title} data</h2>
          </div>
          <p>{rangeLabels[range]} (UTC)</p>
        </header>
        <div className="board-drawer-body">
          <nav className="board-drawer-action-rail" aria-label="Chart data actions">
            <DrawerReturnAction label="Close chart data" onReturn={() => drawerRef.current?.close()} />
          </nav>
          <div className="project-drawer-content" tabIndex={0} role="region" aria-label="Chart data table">
            <table>
              <caption className="sr-only">{rangeLabels[range]} {labels.table} (UTC)</caption>
              <thead>
                <tr>
                  <th scope="col">Period</th>
                  <th scope="col">{labels.countColumn}</th>
                </tr>
              </thead>
              <tbody>
                {points.map(({ periodStart, label, count }) => (
                  <tr key={periodStart}>
                    <th scope="row">{label}</th>
                    <td>{count}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </dialog>
    </>
  )
}

export function TimelineSection({ labels, loadHistory, description }: {
  description?: string
  labels: HistoryLabels
  loadHistory: (range: TimelineRange) => Promise<TimelineData>
}) {
  const titleId = useId()
  const [range, setRange] = useState<TimelineRange>('CurrentYear')
  const [isRangePending, setIsRangePending] = useState(false)
  const [failure, setFailure] = useState<{ message: string; hideHistory: boolean } | null>(null)
  const rangeSelectRef = useRef<HTMLSelectElement>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const viewDataButtonRef = useRef<HTMLButtonElement>(null)
  const drawerRef = useRef<HTMLDialogElement>(null)
  const pendingByRange = useRef(new Map<TimelineRange, Promise<TimelineData>>())

  const dismissUnavailableData = useCallback(() => {
    const drawer = drawerRef.current
    const shouldRestoreFocus = drawer?.open || document.activeElement === viewDataButtonRef.current
    if (drawer?.open) {
      drawer.close()
    }
    if (shouldRestoreFocus) {
      rangeSelectRef.current?.focus()
    }
  }, [])

  const load = useCallback(() => {
    const requests = pendingByRange.current
    const pending = requests.get(range)
    if (pending) {
      return pending
    }

    // Reuse an unfinished request when the same range is reselected. The query hook still gates updates.
    const request = loadHistory(range).finally(() => {
      if (requests.get(range) === request) {
        requests.delete(range)
      }
    })
    requests.set(range, request)
    return request
  }, [loadHistory, range])
  const handleError = useCallback((error: unknown) => {
    const accessDenied = error instanceof ApiError && (error.status === 401 || error.status === 403)
    if (accessDenied) {
      // A request started before access was denied must not restore the chart.
      pendingByRange.current.clear()
      dismissUnavailableData()
    }
    setIsRangePending(false)
    setFailure(previous => ({
      message: accessDenied
        ? `You do not have permission to view ${labels.title.toLowerCase()}.`
        : `Unable to load ${labels.history.toLowerCase()} for ${rangeLabels[range]}. Please try again.`,
      hideHistory: accessDenied || previous?.hideHistory === true,
    }))
  }, [dismissUnavailableData, labels.history, labels.title, range])
  const handleSuccess = useCallback((nextHistory: TimelineData) => {
    if (nextHistory.periods.length === 0) {
      dismissUnavailableData()
    }
    if (headingRef.current === document.activeElement) {
      rangeSelectRef.current?.focus()
    }
    setIsRangePending(false)
    setFailure(null)
  }, [dismissUnavailableData])

  const { data, isLoading, reload, reset, invalidatePendingRequest } = useRequestQuery({
    load,
    onError: handleError,
    onSuccess: handleSuccess,
  })
  const history = failure?.hideHistory ? null : data
  const hasChartData = Boolean(history?.periods.length)
  const isPending = isLoading || isRangePending
  const loading = !failure && isPending

  function changeRange(nextRange: TimelineRange) {
    if (nextRange === range) {
      return
    }

    if (failure?.hideHistory) {
      reset()
    } else {
      invalidatePendingRequest()
    }
    setFailure(null)
    setIsRangePending(true)
    setRange(nextRange)
  }

  return (
    <section className="state-panel admin-history-section" aria-labelledby={titleId}>
      <h2 id={titleId} ref={headingRef} className="admin-dashboard-section-heading" tabIndex={-1}>{labels.title}</h2>

      {description ? <p>{description}</p> : null}

      <div className="admin-history-toolbar">
        <div className="admin-history-caption">
          <span aria-hidden={!history}>Showing {rangeLabels[history?.range ?? range]} (UTC)</span>
          <span
            role="status"
            aria-hidden={!loading}
            aria-label={loading ? `Loading ${rangeLabels[range].toLowerCase()} ${labels.history.toLowerCase()}` : undefined}
          >
            Loading…
          </span>
        </div>
        <label className="dashboard-filter-field">
          <span>Date range</span>
          <select
            ref={rangeSelectRef}
            value={range}
            onChange={event => changeRange(event.target.value as TimelineRange)}
          >
            {Object.entries(rangeLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
      </div>

      <div className={history ? 'admin-history-body' : 'admin-history-body admin-history-body-no-data'}>
        <div className="admin-history-frame">
          <div className="admin-history-chart-area">
            {history && (hasChartData
              ? <HistoryChart {...history} labels={labels} drawerRef={drawerRef} />
              : <p>No {labels.history.toLowerCase()} is available for this range.</p>)}
            {isPending ? (
              <div
                className={history
                  ? 'admin-history-skeleton admin-history-skeleton-refresh'
                  : 'admin-history-skeleton'}
                aria-hidden="true"
              />
            ) : null}
          </div>
          <div className="admin-history-data-action" aria-hidden={!hasChartData}>
            <button
              ref={viewDataButtonRef}
              className="secondary-button"
              type="button"
              aria-haspopup="dialog"
              disabled={!hasChartData}
              onClick={event => {
                event.currentTarget.focus()
                drawerRef.current?.showModal()
              }}
            >
              View {labels.data}
            </button>
          </div>
        </div>
        {failure ? (
          <DashboardSectionError
            title={`${labels.history} unavailable`}
            message={failure.message}
            headingRef={headingRef}
            isRetrying={isLoading}
            onRetry={reload}
          />
        ) : null}
      </div>
    </section>
  )
}
