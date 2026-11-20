import { useCallback, useRef, useState } from 'react'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'
import { useDebouncedValue } from '../../lib/useDebouncedValue'
import { DashboardSectionError } from './DashboardSectionError'
import { LoadingIndicator } from '../../components/StateComponents'
import { getDefaultProgressProject, getProgressProjects, getProjectOutcomes, type ProgressProject, type ProjectOutcomes } from './userDashboardApi'
import './projectProgress.css'

const outcomes = [
  { key: 'unfinished', label: 'Unfinished', color: '#64748b' },
  { key: 'completed', label: 'Completed', color: '#16835d' },
  { key: 'cancelled', label: 'Cancelled', color: '#bd7410' },
  { key: 'rejected', label: 'Rejected', color: '#c94451' },
] as const

function OutcomeChart({ project, statistics }: { project: ProgressProject; statistics: ProjectOutcomes }) {
  const percentage = (count: number) => statistics.totalTasks > 0 ? count / statistics.totalTasks * 100 : 0
  const segments = []
  let offset = 0
  for (const outcome of outcomes) {
    const size = percentage(statistics[outcome.key])
    segments.push({ ...outcome, size, start: offset })
    offset += size
  }
  return <div className="project-progress-data">
    <div className="project-progress-doughnut" aria-hidden="true">
      <svg viewBox="0 0 120 120">
        <circle cx="60" cy="60" r="45" fill="none" stroke="var(--border)" strokeWidth="18" />
        {segments.map(({ key, color, size, start }) => (
          <circle key={key} cx="60" cy="60" r="45" pathLength="100" fill="none"
            stroke={color} strokeWidth="18" strokeDasharray={`${size} ${100 - size}`}
            strokeDashoffset={-start} transform="rotate(-90 60 60)" />
        ))}
      </svg>
      <span><strong>{statistics.totalTasks}</strong><span>Tasks</span></span>
    </div>
    <div className="project-progress-text">
      <p>Total eligible tasks: <strong>{statistics.totalTasks}</strong></p>
      <table aria-label={`Task outcomes for ${project.name}`}>
        <thead><tr><th scope="col">Outcome</th><th scope="col">Count</th><th scope="col">Percentage</th></tr></thead>
        <tbody>{outcomes.map(outcome => <tr key={outcome.key}>
          <th scope="row"><span className="project-progress-swatch" style={{ background: outcome.color }} aria-hidden="true" />{outcome.label}</th>
          <td>{statistics[outcome.key]}</td><td>{percentage(statistics[outcome.key]).toFixed(1)}%</td>
        </tr>)}</tbody>
      </table>
    </div>
  </div>
}

export function ProjectProgressSection() {
  const headingRef = useRef<HTMLHeadingElement>(null)
  const optionsHeadingRef = useRef<HTMLHeadingElement>(null)
  const inputRef = useRef<HTMLInputElement>(null)
  const optionsRef = useRef<HTMLDivElement>(null)
  const [selected, setSelected] = useState<ProgressProject | null>(null)
  const [notice, setNotice] = useState('')
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [activeIndex, setActiveIndex] = useState(-1)
  const debouncedSearch = useDebouncedValue(search)
  const [defaultFailure, setDefaultFailure] = useState('')
  const defaultSuccess = useCallback((project: ProgressProject | null) => {
    setDefaultFailure('')
    setSelected(current => current ?? project)
  }, [])
  const defaultError = useCallback(() => setDefaultFailure('Unable to select your most recently updated project. Please try again.'), [])
  const initial = useRequestQuery({ load: getDefaultProgressProject, onSuccess: defaultSuccess, onError: defaultError })
  const loadProjects = useCallback(async () => ({ search: debouncedSearch, result: await getProgressProjects(debouncedSearch, page) }), [debouncedSearch, page])
  const [loadedProjects, setLoadedProjects] = useState<Awaited<ReturnType<typeof loadProjects>> | null>(null)
  const [lookupFailure, setLookupFailure] = useState<{ load: typeof loadProjects; message: string } | null>(null)
  const lookupError = useCallback(() => setLookupFailure({ load: loadProjects, message: 'Unable to load project options. Please try again.' }), [loadProjects])
  const lookupSuccess = useCallback((next: Awaited<ReturnType<typeof loadProjects>>) => {
    setLookupFailure(null)
    setLoadedProjects(previous => {
      if (next.result.pageNumber === 1 || previous?.search !== next.search) return next
      const existingIds = new Set(previous.result.items.map(project => project.projectId))
      return {
        ...next,
        result: { ...next.result, items: [...previous.result.items, ...next.result.items.filter(project => !existingIds.has(project.projectId))] },
      }
    })
    if (document.activeElement === optionsHeadingRef.current) {
      inputRef.current?.focus({ preventScroll: true })
    }
  }, [])
  const lookup = useRequestQuery({ load: loadProjects, onError: lookupError, onSuccess: lookupSuccess })
  const loadOutcomes = useCallback(async () => ({ project: selected!, statistics: await getProjectOutcomes(selected!.projectId) }), [selected])
  const [progressFailure, setProgressFailure] = useState<{ load: typeof loadOutcomes; message: string } | null>(null)
  const progressError = useCallback((error: unknown) => {
    if (error instanceof ApiError && [403, 404, 409].includes(error.status)) {
      setSelected(null)
      setNotice('The selected project is no longer accessible or active. Choose another project.')
      setProgressFailure(null)
    } else {
      setProgressFailure({ load: loadOutcomes, message: 'Unable to load project progress. Please try again.' })
    }
  }, [loadOutcomes])
  const progressSuccess = useCallback(() => {
    setProgressFailure(null)
    setNotice('')
  }, [])
  const progress = useRequestQuery({ enabled: Boolean(selected), load: loadOutcomes, onError: progressError, onSuccess: progressSuccess })
  const lookupMessage = search === debouncedSearch && lookupFailure?.load === loadProjects ? lookupFailure.message : ''
  const optionsCurrent = loadedProjects?.search === search && search === debouncedSearch
  const options = optionsCurrent ? loadedProjects?.result.items ?? [] : []
  const lookupBusy = lookup.isLoading || search !== debouncedSearch || (!lookupMessage && (!optionsCurrent || loadedProjects?.result.pageNumber !== page))
  const canChooseOption = optionsCurrent
  const hasMoreProjects = Boolean(loadedProjects && loadedProjects.result.pageNumber < loadedProjects.result.totalPages)
  const progressMessage = progressFailure?.load === loadOutcomes ? progressFailure.message : ''
  const progressBusy = Boolean(selected) && (progress.isLoading || (!progressMessage && progress.data?.project.projectId !== selected?.projectId))
  // Never present another project's counts under the current selection.
  const displayedProgress = selected && !notice && progress.data?.project.projectId === selected.projectId
    ? progress.data
    : null

  function loadMoreProjects() {
    if (lookupBusy || lookupMessage || !optionsCurrent || !hasMoreProjects) return
    setPage(current => current === loadedProjects?.result.pageNumber ? current + 1 : current)
  }

  function choose(project: ProgressProject) {
    initial.invalidatePendingRequest()
    setSelected(current => current?.projectId === project.projectId ? current : project)
    setDefaultFailure('')
    inputRef.current?.focus()
    setOpen(false)
    setActiveIndex(-1)
  }

  return <section className="state-panel user-dashboard-section project-progress-section" aria-labelledby="project-progress">
    <div className="project-progress-heading">
    <div className="assigned-tasks-title">
      <h2 id="project-progress" className="dashboard-section-heading" tabIndex={-1} ref={headingRef}>Project Progress</h2>
      <LoadingIndicator active={initial.isLoading || progressBusy}
        announce={!defaultFailure && !progressMessage}
        label={selected ? `Loading progress for ${selected.name}…` : 'Selecting your most recently updated active project…'} />
    </div>
    {selected ? <button type="button" className="secondary-button project-progress-refresh" disabled={progressBusy} onClick={() => void progress.reload()}>Refresh</button> : null}
    </div>
    <div className="project-progress-picker dashboard-filter-field" onBlur={event => {
      if (!event.currentTarget.contains(event.relatedTarget)) { setOpen(false); setActiveIndex(-1) }
    }}>
      <label htmlFor="progress-project">Project</label>
      <div className="project-progress-control task-select-picker">
      <div className="project-progress-trigger">
      <input id="progress-project" className="task-select-trigger" ref={inputRef} role="combobox" aria-expanded={open}
        aria-controls={open ? 'progress-project-options' : undefined} aria-autocomplete="list"
        aria-activedescendant={open && canChooseOption && options[activeIndex] ? `progress-option-${activeIndex}` : undefined}
        value={open ? search : selected?.name ?? ''} placeholder="Search active projects"
        onFocus={event => {
          // Returning from retry preserves the current search, pages, and active option.
          if (optionsHeadingRef.current && event.relatedTarget === optionsHeadingRef.current) return
          setOpen(true); setSearch(''); setPage(1); setActiveIndex(-1)
        }}
        onClick={() => setOpen(true)}
        onChange={event => { setSearch(event.target.value); setPage(1); setActiveIndex(-1); setOpen(true) }}
        onKeyDown={event => {
          if (event.key === 'Escape') { event.preventDefault(); setOpen(false); setActiveIndex(-1) }
          if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault(); setOpen(true)
            if (canChooseOption && options.length) {
              const direction = event.key === 'ArrowDown' ? 1 : -1
              if (direction === 1 && activeIndex === options.length - 1 && hasMoreProjects) {
                loadMoreProjects()
                return
              }
              let nextIndex = (activeIndex + direction + options.length) % options.length
              if (activeIndex < 0) nextIndex = direction === 1 ? 0 : options.length - 1
              setActiveIndex(nextIndex)
              optionsRef.current?.querySelector(`#progress-option-${nextIndex}`)?.scrollIntoView?.({ block: 'nearest' })
            }
          }
          if (event.key === 'Enter' && open) {
            event.preventDefault()
            if (canChooseOption && options[activeIndex]) choose(options[activeIndex])
          }
        }} />
      <span className="task-select-chevron" aria-hidden="true" />
      </div>
      {open ? <div className="project-progress-popup task-select-options">
        <h3 ref={optionsHeadingRef} tabIndex={-1} className="sr-only">Project options</h3>
        <div className="project-progress-options-status">
          <LoadingIndicator active={lookupBusy} label="Loading project options…" />
          <span role="status">
            {!lookupBusy && optionsCurrent ? `${loadedProjects?.result.totalCount ?? 0} matching projects` : null}
            {!lookupBusy && !optionsCurrent ? 'Project options unavailable.' : null}
          </span>
        </div>
        {lookupMessage ? <DashboardSectionError title="Project options unavailable" message={lookupMessage} isRetrying={lookup.isLoading} headingRef={optionsHeadingRef} onRetry={lookup.reload} /> : null}
        <div id="progress-project-options" ref={optionsRef} role="listbox" aria-label="Active projects" aria-busy={lookupBusy}
          onScroll={event => {
            const list = event.currentTarget
            if (list.scrollHeight - list.scrollTop - list.clientHeight <= 40) loadMoreProjects()
          }}>
          {options.map((project, index) => <button type="button" role="option" id={`progress-option-${index}`}
            key={project.projectId} tabIndex={-1} aria-selected={project.projectId === selected?.projectId}
            aria-disabled={!canChooseOption} className={`task-select-option${activeIndex === index ? ' project-progress-option-active' : ''}`}
            onMouseDown={event => event.preventDefault()} onMouseEnter={() => setActiveIndex(index)}
            onClick={() => { if (canChooseOption) choose(project) }}>{project.name}</button>)}
        </div>
        {!lookupBusy && !lookupMessage && options.length === 0 ? <p>No matching active projects.</p> : null}
        {hasMoreProjects && !lookupBusy && !lookupMessage ? <p className="project-progress-more-hint">Scroll for more projects, or type to search.</p> : null}
      </div> : null}
      </div>
    </div>
    {defaultFailure ? <DashboardSectionError title="Project selection unavailable" message={defaultFailure} isRetrying={initial.isLoading} headingRef={headingRef} onRetry={initial.reload} /> : null}
    {notice && !selected ? <p role="status">{notice}</p> : null}
    {progressMessage ? <DashboardSectionError title="Project progress unavailable" message={progressMessage} isRetrying={progress.isLoading} headingRef={headingRef} onRetry={progress.reload} /> : null}
    <div className="project-progress-content">
      {(initial.isLoading || progressBusy) && !displayedProgress ? (
        <div className="project-progress-skeleton" aria-hidden="true">
          <div className="project-progress-skeleton-ring" />
          <div className="project-progress-skeleton-counts">
            {outcomes.map(({ key }) => <span key={key} className="assigned-tasks-placeholder" />)}
          </div>
        </div>
      ) : null}
      {progressBusy && displayedProgress ? <div className="admin-history-skeleton admin-history-skeleton-refresh" aria-hidden="true" /> : null}
      {displayedProgress ? <OutcomeChart project={displayedProgress.project} statistics={displayedProgress.statistics} /> : null}
      {!selected && !initial.isLoading && !defaultFailure && !notice ? <p>No eligible active projects. Join or create an active project to view progress.</p> : null}
    </div>
  </section>
}
