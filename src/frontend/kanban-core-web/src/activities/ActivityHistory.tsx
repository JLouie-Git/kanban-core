import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { LoadingIndicator } from '../components/StateComponents'
import { toReadableRequestError, useRequestQuery } from '../lib/requestState'
import {
  ACCOUNT_ACTIVITY_EVENT_TYPES,
  ACCOUNT_PASSWORD_CHANGED,
  ACTIVITY_EVENT_TYPES,
  activityPath,
  getActivities,
  type ActivityPage,
  type ActivityResource,
  type ActivityFilters,
  type ActivityUser,
} from './activitiesApi'
import { toActivityDateBound } from './activityDateBounds'
import './activityHistory.css'

function readableName(value: string) {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2')
}

const ACTIVITY_HOURS = Array.from({ length: 12 }, (_, index) => ({
  id: String(index + 1),
  name: String(index + 1),
}))
const ACTIVITY_MINUTES = [{ id: '00', name: '00' }, { id: '30', name: '30' }]
const ACTIVITY_PERIODS = [{ id: 'AM', name: 'AM' }, { id: 'PM', name: 'PM' }]

function ActivityDateFilter({ label, value, onChange }: {
  label: string
  value: string
  onChange: (value: string) => void
}) {
  const id = useId()
  const [isOpen, setIsOpen] = useState(false)
  const triggerRef = useRef<HTMLInputElement>(null)
  const dateRef = useRef<HTMLInputElement>(null)
  const [date = '', time = '00:00'] = value.split('T')
  const [hour, minute] = time.split(':')
  const displayHour = Number(hour) % 12 || 12
  const period = Number(hour) < 12 ? 'AM' : 'PM'

  function changeHour(nextHour: number, nextPeriod: string) {
    let hour24 = nextHour % 12
    if (nextPeriod === 'PM') hour24 += 12
    onChange(`${date}T${String(hour24).padStart(2, '0')}:${minute}`)
  }

  useEffect(() => {
    if (isOpen) dateRef.current?.focus()
  }, [isOpen])

  function closePicker() {
    setIsOpen(false)
    triggerRef.current?.focus()
  }

  return <div className="activity-filter-field activity-date-picker" data-date-picker-open={isOpen}
    onBlur={event => {
      if (!event.currentTarget.contains(event.relatedTarget)) setIsOpen(false)
    }}
    onKeyDown={event => {
      if (event.key !== 'Escape' || !isOpen) return
      const target = event.target as HTMLElement
      if (target.getAttribute('role') === 'combobox' && target.getAttribute('aria-expanded') === 'true') return
      event.preventDefault()
      event.stopPropagation()
      closePicker()
    }}>
    <label htmlFor={id}>{label}</label>
    <div className="activity-date-trigger">
      <input id={id} ref={triggerRef} type="datetime-local" step="1800" value={value} readOnly
        aria-haspopup="dialog" aria-expanded={isOpen} aria-controls={`${id}-picker`}
        onClick={() => setIsOpen(current => !current)}
        onKeyDown={event => {
          if (event.key === 'Enter' || event.key === ' ' || event.key === 'ArrowDown') {
            event.preventDefault()
            setIsOpen(true)
          }
        }} />
      <svg className="activity-calendar-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true">
        <rect x="3" y="5" width="18" height="16" rx="2" /><path d="M16 3v4M8 3v4M3 11h18M7 15h2m2 0h2m2 0h2M7 18h2m2 0h2" />
      </svg>
    </div>
    {isOpen && <div id={`${id}-picker`} className="activity-date-popup" role="dialog" aria-label={`${label} selection`}>
      <label><span className="activity-date-section-heading">Date</span>
        <input ref={dateRef} type="date" value={date}
          onChange={event => onChange(event.target.value ? `${event.target.value}T${time}` : '')} />
      </label>
      <fieldset className="activity-time-options" disabled={!date}>
        <legend className="activity-date-section-heading">Time</legend>
        <ActivityFilterDropdown label="Hour" value={String(displayHour)} placeholder="Hour" options={ACTIVITY_HOURS}
          onChange={nextHour => changeHour(Number(nextHour), period)} />
        <ActivityFilterDropdown label="Minute" value={minute} placeholder="Minute" options={ACTIVITY_MINUTES}
          onChange={nextMinute => onChange(`${date}T${hour}:${nextMinute}`)} />
        <ActivityFilterDropdown label="AM/PM" value={period} placeholder="AM/PM" options={ACTIVITY_PERIODS}
          onChange={nextPeriod => changeHour(displayHour, nextPeriod)} />
      </fieldset>
      <div className="activity-filter-actions">
        <button type="button" className="secondary-button" onClick={() => { onChange(''); closePicker() }}>Clear</button>
        <button type="button" className="primary-action-button" onClick={closePicker}>Done</button>
      </div>
    </div>}
  </div>
}

function ActivityFilterDropdown({ label, value, options, placeholder, editable = false, searchable = false, onChange }: {
  label: string
  value: string
  options: { id: string; name: string; selectedName?: string }[]
  placeholder: string
  editable?: boolean
  searchable?: boolean
  onChange: (value: string) => void
}) {
  const id = useId()
  const [isOpen, setIsOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(-1)
  const [searchText, setSearchText] = useState<string | null>(null)
  const optionRefs = useRef<(HTMLButtonElement | null)[]>([])
  const selected = options.find(option => option.id === value)
  const searchTerm = searchText?.trim().toLowerCase() ?? ''
  const visibleOptions = searchTerm ? options.filter(option =>
    option.name.toLowerCase().includes(searchTerm) || option.id.toLowerCase().includes(searchTerm)) : options
  const activeOption = visibleOptions[activeIndex]
  let displayValue = selected?.name ?? ''
  if (editable) {
    displayValue = value
    if (value && selected) displayValue = selected.selectedName ?? selected.name
  }
  if (searchable && searchText !== null) displayValue = searchText

  function closeList() {
    setIsOpen(false)
    setSearchText(null)
    setActiveIndex(-1)
  }

  function selectOption(option: typeof options[number]) {
    onChange(option.id)
    closeList()
  }

  useEffect(() => {
    if (isOpen && activeIndex >= 0) optionRefs.current[activeIndex]?.scrollIntoView?.({ block: 'nearest' })
  }, [isOpen, activeIndex, searchTerm])

  function activate(index: number) {
    setActiveIndex(index)
    setIsOpen(true)
  }

  return <div className="activity-filter-field">
    <label htmlFor={id}>{label}</label>
    <div className="task-select-picker" onBlur={closeList}>
      <div className="activity-filter-trigger">
        <input
          id={id}
          className="task-select-trigger"
          role="combobox"
          aria-expanded={isOpen}
          aria-controls={`${id}-options`}
          aria-autocomplete={editable || searchable ? 'list' : 'none'}
          aria-activedescendant={isOpen && activeOption ? `${id}-option-${activeIndex}` : undefined}
          readOnly={!editable && !searchable}
          value={displayValue}
          placeholder={placeholder}
          onFocus={event => { if (searchable) event.currentTarget.select() }}
          onClick={() => {
            if (isOpen && !searchable) closeList()
            else if (!isOpen) {
              setIsOpen(true)
              setActiveIndex(visibleOptions.findIndex(option => option.id === value))
            }
          }}
          onChange={event => {
            if (searchable) {
              setSearchText(event.target.value)
              setActiveIndex(0)
              setIsOpen(true)
            } else if (editable) {
              onChange(event.target.value)
              setActiveIndex(-1)
              setIsOpen(true)
            }
          }}
          onKeyDown={event => {
            if (event.key === 'Escape' && isOpen) {
              event.preventDefault()
              event.stopPropagation()
              closeList()
            } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
              event.preventDefault()
              if (visibleOptions.length === 0) return
              const direction = event.key === 'ArrowDown' ? 1 : -1
              if (activeIndex < 0) activate(direction === 1 ? 0 : visibleOptions.length - 1)
              else activate((activeIndex + direction + visibleOptions.length) % visibleOptions.length)
            } else if (isOpen && (event.key === 'Home' || event.key === 'End') && !editable && searchText === null) {
              event.preventDefault()
              activate(event.key === 'Home' ? 0 : visibleOptions.length - 1)
            } else if (event.key === 'Enter' || (event.key === ' ' && !editable && !searchable)) {
              event.preventDefault()
              if (isOpen && activeOption) selectOption(activeOption)
              else if (isOpen && !searchable) closeList()
              else setIsOpen(true)
            }
          }}
        />
        <span className="task-select-chevron" aria-hidden="true" />
      </div>
      {isOpen && <div id={`${id}-options`} className="task-select-options" role="listbox" aria-label={`${label} options`}>
        {visibleOptions.length === 0 && <p className="activity-filter-no-options" role="status">No matching event types.</p>}
        {visibleOptions.map((option, index) => <button
          key={option.id}
          id={`${id}-option-${index}`}
          ref={element => { optionRefs.current[index] = element }}
          type="button"
          role="option"
          className={`task-select-option${activeIndex === index ? ' activity-filter-option-active' : ''}`}
          aria-selected={option.id === value}
          tabIndex={-1}
          onMouseDown={event => event.preventDefault()}
          onMouseEnter={() => setActiveIndex(index)}
          onClick={() => selectOption(option)}
        >{option.name}</button>)}
      </div>}
    </div>
  </div>
}

function ActivityTableEntry({ activity }: { activity: ActivityPage['items'][number] }) {
  const [isExpanded, setIsExpanded] = useState(false)
  const detailsId = useId()
  const resourceActivity = 'entity' in activity ? activity : null
  let entityLabel = resourceActivity?.entity.name ?? resourceActivity?.entity.id ?? 'Account'
  if (resourceActivity?.entityType === 'ProjectMember' && resourceActivity.affectedMember) {
    entityLabel = resourceActivity.affectedMember.displayName
  }
  // Password events are metadata-only, even if a response unexpectedly contains fields.
  const fieldChanges = activity.eventType === ACCOUNT_PASSWORD_CHANGED ? [] : activity.fieldChanges

  return (
    <tbody className="activity-table-entry">
      <tr className="activity-table-summary" onClick={() => setIsExpanded(current => !current)}>
        <td>
          <button
            type="button"
            className="activity-expand-button"
            aria-label={`${readableName(activity.eventType)}: ${entityLabel}`}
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
            <span className="activity-context">{entityLabel}</span>
          </span>
        </td>
        <td>{readableName(activity.action)}</td>
        <td className="activity-date"><time dateTime={activity.occurredAt}>{new Date(activity.occurredAt).toLocaleString()}</time></td>
      </tr>
      <tr hidden={!isExpanded}>
        <td colSpan={5} className="activity-details-cell">
          <div id={detailsId} hidden={!isExpanded} className="activity-details">
            {isExpanded && <>
              {resourceActivity?.board?.name && <p className="activity-resource-context"><span>Board:</span> <strong>{resourceActivity.board.name}</strong></p>}
              {resourceActivity?.task?.name && <p className="activity-resource-context"><span>Task:</span> <strong>{resourceActivity.task.name}</strong></p>}
              {resourceActivity?.affectedMember && <p>Member: {resourceActivity.affectedMember.displayName}</p>}
              {resourceActivity?.previousOwner && <p>Previous owner: {resourceActivity.previousOwner.displayName}</p>}
              {resourceActivity?.newOwner && <p>New owner: {resourceActivity.newOwner.displayName}</p>}
              {fieldChanges.length === 0 ? (
                <small className="activity-detail-tip">No field changes were recorded for this activity.</small>
              ) : (
                <div className="activity-comparison">
                  {(['Before', 'After'] as const).map(side => (
                    <section key={side} aria-label={side}>
                      <h3 className="activity-value-heading">{side}</h3>
                      <dl className="activity-changes">
                        {fieldChanges.map((change, index) => (
                          <div key={`${change.fieldName}-${index}`}>
                            <dt>{readableName(change.fieldName)}</dt>
                            <dd className="activity-value">{side === 'Before'
                              ? change.oldValueLabel ?? change.oldValue ?? 'Not set'
                              : change.newValueLabel ?? change.newValue ?? 'Not set'}</dd>
                          </div>
                        ))}
                      </dl>
                    </section>
                  ))}
                </div>
              )}
            </>}
          </div>
        </td>
      </tr>
    </tbody>
  )
}

export function ActivityTimeline({ activities }: { activities: ActivityPage['items'] }) {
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

export function ActivityHistoryModal({ path, eventTypes = ACTIVITY_EVENT_TYPES, onClose }: {
  path: string
  eventTypes?: readonly string[]
  onClose: () => void
}) {
  const [pendingFilters, setPendingFilters] = useState({ actor: '', eventType: '', startAt: '', endAt: '' })
  const [submittedFilters, setSubmittedFilters] = useState(pendingFilters)
  const [request, setRequest] = useState<{ filters: ActivityFilters; cursor: string | null }>({ filters: {}, cursor: null })
  const [displayedFilters, setDisplayedFilters] = useState<ActivityFilters | null>(null)
  const [validationError, setValidationError] = useState('')
  const [dateAdjustmentNotice, setDateAdjustmentNotice] = useState('')
  // Preserve the failure message and Retry control while a retry is pending.
  const [requestError, setRequestError] = useState('')
  const [isStartingRequest, setIsStartingRequest] = useState(false)
  const [activities, setActivities] = useState<ActivityPage['items']>([])
  const [actors, setActors] = useState<ActivityUser[]>([])
  const dialogRef = useRef<HTMLElement>(null)
  const closeRef = useRef<HTMLButtonElement>(null)
  // Guard repeated clicks synchronously, before disabled controls render.
  const pendingRequest = useRef<string | null>(null)
  const load = useCallback(() => {
    pendingRequest.current = JSON.stringify(request)
    return getActivities(path, request.cursor, request.filters)
  }, [path, request])
  const onSuccess = useCallback((page: ActivityPage) => {
    pendingRequest.current = null
    setIsStartingRequest(false)
    setRequestError('')
    setDisplayedFilters(request.filters)
    setActivities(current => request.cursor ? [...current, ...page.items] : page.items)
    setActors(current => {
      const byId = new Map(current.map(actor => [actor.userId, actor]))
      for (const activity of page.items) {
        if (activity.actor.userId) byId.set(activity.actor.userId, activity.actor)
      }
      return [...byId.values()]
    })
  }, [request])
  const onError = useCallback((error: unknown) => {
    pendingRequest.current = null
    setIsStartingRequest(false)
    setRequestError(toReadableRequestError(error))
  }, [])
  const { data, isLoading: isQueryLoading, reload, invalidatePendingRequest } = useRequestQuery({ load, onSuccess, onError })
  const isLoading = isStartingRequest || isQueryLoading

  function startRequest(filters: ActivityFilters, cursor: string | null = null) {
    const next = { filters, cursor }
    const key = JSON.stringify(next)
    if (pendingRequest.current === key) return
    invalidatePendingRequest()
    setIsStartingRequest(true)
    pendingRequest.current = key
    setRequestError('')
    setRequest(next)
  }

  function applyFilters(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const filters: ActivityFilters = {}
    const actor = pendingFilters.actor.trim()
    if (actor === 'system') filters.systemOnly = true
    else if (actor) filters.actorUserId = actor
    if (pendingFilters.eventType) filters.eventType = pendingFilters.eventType
    let dateBoundsAdjusted = false
    for (const key of ['startAt', 'endAt'] as const) {
      if (!pendingFilters[key]) continue
      const date = new Date(pendingFilters[key])
      if (!Number.isFinite(date.getTime())) {
        setValidationError('Choose a valid date and time.')
        return
      }
      filters[key] = date.toISOString()
    }
    if (filters.startAt && filters.endAt && filters.startAt >= filters.endAt) {
      setValidationError('Start must be earlier than end.')
      return
    }
    for (const key of ['startAt', 'endAt'] as const) {
      if (!filters[key]) continue
      const selectedBound = filters[key]
      filters[key] = toActivityDateBound(new Date(selectedBound), key)
      if (filters[key] !== selectedBound) dateBoundsAdjusted = true
    }
    let adjustmentNotice = ''
    if (dateBoundsAdjusted) {
      const start = filters.startAt ? `${new Date(filters.startAt).toLocaleString()} (inclusive)` : 'No start limit'
      const end = filters.endAt ? `${new Date(filters.endAt).toLocaleString()} (exclusive)` : 'Latest activity'
      adjustmentNotice = `Date range expanded to UTC half-hour boundaries. Effective local range: ${start} to ${end}.`
    }
    setDateAdjustmentNotice(adjustmentNotice)
    setValidationError('')
    setSubmittedFilters(pendingFilters)
    startRequest(filters)
  }

  function clearFilters() {
    const empty = { actor: '', eventType: '', startAt: '', endAt: '' }
    setPendingFilters(empty)
    setSubmittedFilters(empty)
    setValidationError('')
    setDateAdjustmentNotice('')
    startRequest({})
  }

  function retry() {
    if (pendingRequest.current) return
    pendingRequest.current = JSON.stringify(request)
    void reload()
  }

  const hasFilters = Object.keys(request.filters).length > 0
  const showingPreviousResults = displayedFilters !== null && displayedFilters !== request.filters
  const hasPaginationError = Boolean(requestError && request.cursor)

  useEffect(() => {
    const previousFocus = document.activeElement
    closeRef.current?.focus()
    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        const activeElement = document.activeElement
        if (activeElement?.closest('[data-date-picker-open="true"]')) return
        if (activeElement?.getAttribute('role') === 'combobox' && activeElement.getAttribute('aria-expanded') === 'true') return
        event.preventDefault()
        event.stopImmediatePropagation()
        onClose()
      }
      if (event.key === 'Tab') {
        const controls = dialogRef.current?.querySelectorAll<HTMLElement>(
          ':is(button, input, select, [href], [tabindex="0"]):not(:disabled):not([tabindex="-1"])',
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
      <form className="activity-filters" onSubmit={applyFilters}>
        <ActivityFilterDropdown label="Actor" value={pendingFilters.actor} placeholder="All actors" editable
          options={[
            { id: '', name: 'All actors' },
            { id: 'system', name: 'System' },
            ...actors.map(actor => ({
              id: actor.userId!,
              name: actor.displayName === actor.email
                ? actor.displayName
                : `${actor.displayName} (${actor.email ?? actor.userId})`,
              selectedName: actor.displayName,
            })),
          ]}
          onChange={actor => setPendingFilters(current => ({ ...current, actor }))} />
        <ActivityFilterDropdown label="Event type" value={pendingFilters.eventType} placeholder="All event types" searchable
          options={[{ id: '', name: 'All event types' }, ...eventTypes.map(type => ({ id: type, name: readableName(type) }))]}
          onChange={eventType => setPendingFilters(current => ({ ...current, eventType }))} />
        <ActivityDateFilter label="Start (inclusive)" value={pendingFilters.startAt}
          onChange={startAt => setPendingFilters(current => ({ ...current, startAt }))} />
        <ActivityDateFilter label="End (exclusive)" value={pendingFilters.endAt}
          onChange={endAt => setPendingFilters(current => ({ ...current, endAt }))} />
        <div className="activity-filter-actions">
          <button type="submit" className="primary-action-button" disabled={isLoading && JSON.stringify(pendingFilters) === JSON.stringify(submittedFilters)}>Apply</button>
          <button type="button" className="secondary-button" disabled={isLoading && !hasFilters && !request.cursor && !Object.values(pendingFilters).some(Boolean)} onClick={clearFilters}>Clear</button>
        </div>
        <small className="activity-filter-help">Choose an actor suggestion, enter an actor ID, or enter “system”. Dates use local time. Start rounds down and end rounds up to UTC half-hour boundaries when needed; leaving end blank includes the latest activity.</small>
        {dateAdjustmentNotice && <p className="activity-filter-help" aria-live="polite">{dateAdjustmentNotice}</p>}
        {validationError && <p className="form-error" role="alert">{validationError}</p>}
      </form>
      <div className="activity-history-content" aria-busy={isLoading}>
        <ActivityTimeline activities={activities} />
        {showingPreviousResults && <p>Showing previous results until the selected filters load successfully.</p>}
        {!isLoading && !requestError && activities.length === 0 && (
          <p className="activity-empty-state">{hasFilters ? 'No activities match these filters.' : 'No activity yet.'}</p>
        )}
      </div>
      <footer className="activity-history-footer">
        {requestError && <p className="form-error" role="alert">{requestError}</p>}
        {requestError && !hasPaginationError && (
          <button type="button" className="secondary-button" disabled={isLoading} onClick={retry}>
            Retry
          </button>
        )}
        {data?.hasMore && data.nextCursor && (!requestError || hasPaginationError) && (
          // Keep the same control focusable through pagination failures and retries.
          <button
            type="button"
            className="secondary-button activity-load-more"
            disabled={showingPreviousResults}
            aria-disabled={isLoading || showingPreviousResults}
            onClick={() => {
              if (isLoading || showingPreviousResults || pendingRequest.current) return
              if (hasPaginationError) {
                retry()
                return
              }
              if (data.nextCursor) startRequest(request.filters, data.nextCursor)
            }}
          >
            {hasPaginationError ? 'Retry' : 'Load more'}
          </button>
        )}
        <div className="activity-footer-note">
          <small className="activity-timezone-tip">Times are shown in your local timezone.</small>
          <LoadingIndicator active={isLoading} label="Loading activity…" />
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
    {isOpen && <ActivityHistoryModal key={path} path={path}
      eventTypes={resource.type === 'account' ? ACCOUNT_ACTIVITY_EVENT_TYPES : ACTIVITY_EVENT_TYPES}
      onClose={close} />}
  </>
}
