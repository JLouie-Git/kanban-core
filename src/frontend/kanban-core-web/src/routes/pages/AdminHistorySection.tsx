import { useCallback, useId, useRef, useState } from 'react'
import type { AdminHistory, AdminHistoryRange } from '../../admin/adminHistory'
import { ErrorState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'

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
} satisfies Record<AdminHistoryRange, string>

const periodFormats: Record<AdminHistoryRange, Intl.DateTimeFormatOptions> = {
  Last30Days: { month: 'short', day: 'numeric', year: 'numeric' },
  CurrentYear: { month: 'long', year: 'numeric' },
  Past5Years: { year: 'numeric' },
}

const axisFormats: Record<AdminHistoryRange, Intl.DateTimeFormatOptions> = {
  Last30Days: { month: 'short', day: 'numeric' },
  CurrentYear: { month: 'short' },
  Past5Years: { year: 'numeric' },
}

function HistoryChart({ range, periods, labels }: AdminHistory & { labels: HistoryLabels }) {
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
      <details className="admin-history-data">
        <summary>View {labels.data}</summary>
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
      </details>
    </>
  )
}

export function AdminHistorySection({ labels, loadHistory }: {
  labels: HistoryLabels
  loadHistory: (range: AdminHistoryRange) => Promise<AdminHistory>
}) {
  const titleId = useId()
  const [range, setRange] = useState<AdminHistoryRange>('CurrentYear')
  const [failure, setFailure] = useState<{ message: string; hideHistory: boolean } | null>(null)
  const rangeSelectRef = useRef<HTMLSelectElement>(null)
  const retryButtonRef = useRef<HTMLButtonElement>(null)

  const load = useCallback(() => loadHistory(range), [loadHistory, range])
  const handleError = useCallback((error: unknown) => {
    const accessDenied = error instanceof ApiError && (error.status === 401 || error.status === 403)
    setFailure(previous => ({
      message: accessDenied
        ? `You do not have permission to view ${labels.title.toLowerCase()}.`
        : `Unable to load ${labels.history.toLowerCase()} for ${rangeLabels[range]}. Please try again.`,
      hideHistory: accessDenied || previous?.hideHistory === true,
    }))
  }, [labels.history, labels.title, range])
  const handleSuccess = useCallback(() => {
    if (retryButtonRef.current === document.activeElement) {
      rangeSelectRef.current?.focus()
    }
    setFailure(null)
  }, [])

  const { data, isLoading, reload, reset, invalidatePendingRequest } = useRequestQuery({
    load,
    onError: handleError,
    onSuccess: handleSuccess,
  })
  const history = failure?.hideHistory ? null : data
  const loading = !failure && (isLoading || history?.range !== range)

  function changeRange(nextRange: AdminHistoryRange) {
    if (nextRange === range) {
      return
    }

    if (failure?.hideHistory) {
      reset()
    } else {
      invalidatePendingRequest()
    }
    setFailure(null)
    setRange(nextRange)
  }

  return (
    <section className="state-panel admin-history-section" aria-labelledby={titleId}>
      <h2 id={titleId}>{labels.title}</h2>

      <div className="admin-history-toolbar">
        <div className="admin-history-caption">
          {history ? <span>Showing {rangeLabels[history.range]} (UTC)</span> : null}
          <span
            role="status"
            aria-hidden={!loading}
            aria-label={loading ? `Loading ${rangeLabels[range].toLowerCase()} ${labels.history.toLowerCase()}` : undefined}
          >
            Loading…
          </span>
        </div>
        <label className="admin-filter-field">
          <span>Date range</span>
          <select
            ref={rangeSelectRef}
            value={range}
            onChange={event => changeRange(event.target.value as AdminHistoryRange)}
          >
            {Object.entries(rangeLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
      </div>

      <div className="admin-history-body">
        {history && (history.periods.length > 0
          ? <HistoryChart {...history} labels={labels} />
          : <p>No {labels.history.toLowerCase()} is available for this range.</p>)}
        {!history && loading ? <div className="admin-history-skeleton" aria-hidden="true" /> : null}
        {failure ? (
          <ErrorState
            title={`${labels.history} unavailable`}
            message={failure.message}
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
                <span className="admin-history-retry-status" role="status">{isLoading ? 'Retrying…' : ''}</span>
              </>
            )}
          />
        ) : null}
      </div>
    </section>
  )
}
