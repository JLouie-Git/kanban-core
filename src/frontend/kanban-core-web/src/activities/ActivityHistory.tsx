import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { toReadableRequestError, useRequestQuery } from '../lib/requestState'
import { activityPath, getActivities, type Activity, type ActivityResource } from './activitiesApi'
import './activityHistory.css'

function readableName(value: string) {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2')
}

function ActivityTableEntry({ activity }: { activity: Activity }) {
  const [isExpanded, setIsExpanded] = useState(false)
  const detailsId = useId()

  return (
    <tbody className="activity-table-entry">
      <tr className="activity-table-summary" onClick={() => setIsExpanded(current => !current)}>
        <td>
          <button
            type="button"
            className="activity-expand-button"
            aria-label={`${readableName(activity.eventType)}: ${activity.entity.name ?? activity.entity.id}`}
            aria-expanded={isExpanded}
            aria-controls={detailsId}
            onClick={event => {
              event.stopPropagation()
              setIsExpanded(current => !current)
            }}
          >
            <svg className="activity-chevron" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7">
              <path d="m9 5 7 7-7 7" />
            </svg>
          </button>
        </td>
        <td><strong>{activity.actor.displayName}</strong></td>
        <td>
          <span className="activity-row-content">
            <strong>{readableName(activity.eventType)}</strong>
            <span className="activity-context">{activity.entity.name ?? activity.entity.id}</span>
          </span>
        </td>
        <td>{readableName(activity.action)}</td>
        <td className="activity-date"><time dateTime={activity.occurredAt}>{new Date(activity.occurredAt).toLocaleString()}</time></td>
      </tr>
      <tr hidden={!isExpanded}>
        <td colSpan={5} className="activity-details-cell">
          <div id={detailsId} hidden={!isExpanded} className="activity-details">
            {isExpanded && <>
              {activity.board?.name && <p className="activity-context">Board: {activity.board.name}</p>}
              {activity.task?.name && <p className="activity-context">Task: {activity.task.name}</p>}
              {activity.affectedMember && <p>Member: {activity.affectedMember.displayName}</p>}
              {activity.previousOwner && <p>Previous owner: {activity.previousOwner.displayName}</p>}
              {activity.newOwner && <p>New owner: {activity.newOwner.displayName}</p>}
              {activity.fieldChanges.length === 0 ? (
                <small className="activity-detail-tip">No field changes were recorded for this activity.</small>
              ) : (
                <dl className="activity-changes">
                  {activity.fieldChanges.map((change, index) => (
                    <div key={`${change.fieldName}-${index}`}>
                      <dt>{readableName(change.fieldName)}</dt>
                      <dd className="activity-comparison">
                        <div>
                          <span className="activity-value-heading">Before</span>
                          <span className="activity-value">{change.oldValueLabel ?? change.oldValue ?? 'Not set'}</span>
                        </div>
                        <div>
                          <span className="activity-value-heading">After</span>
                          <span className="activity-value">{change.newValueLabel ?? change.newValue ?? 'Not set'}</span>
                        </div>
                      </dd>
                    </div>
                  ))}
                </dl>
              )}
            </>}
          </div>
        </td>
      </tr>
    </tbody>
  )
}

export function ActivityTimeline({ activities }: { activities: Activity[] }) {
  // Keep the API's timestamp/ID order and each row's expansion state across loaded pages.
  return (
    <table className="activity-table" aria-label="Activities, newest first">
      <thead>
        <tr>
          <th scope="col" aria-label="Expand activity" />
          <th scope="col">Actor</th>
          <th scope="col">Activity</th>
          <th scope="col">Action</th>
          <th scope="col">Date</th>
        </tr>
      </thead>
      {activities.map(activity => <ActivityTableEntry key={activity.id} activity={activity} />)}
    </table>
  )
}

export function ActivityHistoryModal({ path, onClose }: {
  path: string
  onClose: () => void
}) {
  const [cursor, setCursor] = useState<string | null>(null)
  // Preserve the failure message and Retry control while a retry is pending.
  const [requestError, setRequestError] = useState('')
  const [activities, setActivities] = useState<Activity[]>([])
  const dialogRef = useRef<HTMLElement>(null)
  const closeRef = useRef<HTMLButtonElement>(null)
  const load = useCallback(() => getActivities(path, cursor), [path, cursor])
  const onSuccess = useCallback((page: { items: Activity[] }) => {
    setRequestError('')
    setActivities(current => {
      if (cursor) return [...current, ...page.items]
      return page.items
    })
  }, [cursor])
  const onError = useCallback((error: unknown) => setRequestError(toReadableRequestError(error)), [])
  const { data, isLoading, reload } = useRequestQuery({ load, onSuccess, onError })

  useEffect(() => {
    const previousFocus = document.activeElement
    closeRef.current?.focus()
    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault()
        event.stopImmediatePropagation()
        onClose()
      }
      if (event.key === 'Tab') {
        const controls = dialogRef.current?.querySelectorAll<HTMLElement>(
          'button:not(:disabled), [href], [tabindex="0"]',
        )
        if (!controls?.length) return
        const first = controls[0]
        const last = controls[controls.length - 1]
        if (event.shiftKey && document.activeElement === first) {
          event.preventDefault()
          last.focus()
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault()
          first.focus()
        }
      }
    }
    document.addEventListener('keydown', handleKeyDown, true)
    return () => {
      document.removeEventListener('keydown', handleKeyDown, true)
      if (previousFocus instanceof HTMLElement && previousFocus.isConnected) previousFocus.focus()
    }
  }, [onClose])

  return createPortal(<div
    className="modal-backdrop activity-history-backdrop"
    role="presentation"
  >
    <section
      ref={dialogRef}
      className="create-project-modal activity-history-modal"
      role="dialog"
      aria-modal="true"
      aria-labelledby="activity-history-title"
    >
      <header className="activity-meta">
        <h2 id="activity-history-title">Activity History</h2>
        <button
          ref={closeRef}
          type="button"
          className="project-drawer-close"
          aria-label="Close activity history"
          title="Close activity history"
          onClick={onClose}
        >
          <svg className="project-drawer-close-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
            <path d="M18 6 6 18" />
            <path d="m6 6 12 12" />
          </svg>
        </button>
      </header>
      <div className="activity-history-content" aria-busy={isLoading}>
        <ActivityTimeline activities={activities} />
        {!isLoading && !requestError && activities.length === 0 && <p>No activity yet.</p>}
      </div>
      <footer className="activity-history-footer">
        {requestError && <p role="alert">{requestError}</p>}
        {requestError && (
          <button type="button" className="secondary-button" disabled={isLoading} onClick={() => void reload()}>
            Retry
          </button>
        )}
        {data?.hasMore && data.nextCursor && !requestError && (
          <button type="button" className="secondary-button" disabled={isLoading} onClick={() => setCursor(data.nextCursor)}>
            Load more
          </button>
        )}
        <div className="activity-footer-note">
          <small className="activity-timezone-tip">Times are shown in your local timezone.</small>
          <p className="activity-loading-status" role="status">{isLoading ? 'Loading activity…' : ''}</p>
        </div>
      </footer>
    </section>
  </div>, document.body)
}

export function ActivityHistoryAction({ resource }: { resource: ActivityResource }) {
  const [isOpen, setIsOpen] = useState(false)
  const close = useCallback(() => setIsOpen(false), [])
  const path = activityPath(resource)
  return <>
    <button
      type="button"
      className="project-side-action"
      aria-label={`View ${resource.type} activity history`}
      title="Activity History"
      onClick={() => setIsOpen(true)}
    >
      <svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" strokeWidth="1.7">
        <path d="M3 11a9 9 0 1 1 2.5 7M3 4v7h7M12 7v5l3 2" />
      </svg>
    </button>
    {isOpen && <ActivityHistoryModal key={path} path={path} onClose={close} />}
  </>
}
