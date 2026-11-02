import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ActivityHistoryAction, ActivityTimeline } from '@app/activities/ActivityHistory'
import { getActivities, type Activity, type ActivityPage, type ActivityResource } from '@app/activities/activitiesApi'

vi.mock('@app/activities/activitiesApi', async importOriginal => ({
  ...await importOriginal<typeof import('@app/activities/activitiesApi')>(),
  getActivities: vi.fn(),
}))

function activity(overrides: Partial<Activity> = {}): Activity {
  return {
    id: 'newest', eventType: 'TaskUpdated', action: 'Updated', entityType: 'Task',
    isSignificantTaskActivity: true,
    entity: { id: 'task', name: 'Historical task title', description: null },
    occurredAt: '2026-11-01T16:30:00Z', project: null, board: null, task: null,
    parentCommentId: null, actor: { userId: 'user', displayName: 'Current actor name', email: null },
    affectedMember: null, previousOwner: null, newOwner: null,
    fieldChanges: [
      { fieldName: 'Title', oldValue: 'Old title', newValue: '<script>alert(1)</script>', oldValueLabel: null, newValueLabel: null },
      { fieldName: 'StatusId', oldValue: 'old-status', newValue: 'new-status', oldValueLabel: 'Historical status', newValueLabel: 'Done at the time' },
    ], ...overrides,
  }
}
const page: ActivityPage = { items: [activity()], hasMore: false, nextCursor: null }
function deferred<T>() {
  let resolve!: (value: T) => void
  let reject!: (error: Error) => void
  const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej })
  return { promise, resolve, reject }
}
function open(resource: ActivityResource = { type: 'project', projectId: 'project' }) {
  const view = render(<ActivityHistoryAction resource={resource} />)
  screen.getByRole('button', { name: `View ${resource.type} activity history` }).focus()
  fireEvent.click(screen.getByRole('button', { name: `View ${resource.type} activity history` }))
  return view
}

async function expandFirstActivity() {
  const rows = await screen.findAllByRole('button', { name: /Task Updated/ })
  fireEvent.click(rows[0])
  return rows[0]
}

beforeEach(() => { vi.resetAllMocks(); vi.mocked(getActivities).mockResolvedValue(page) })

describe('Activity timeline', () => {
  it('preserves API order, groups only fields within a record, and safely displays historical values and current actors', () => {
    const older = activity({ id: 'older', occurredAt: '2026-11-01T15:30:00Z', fieldChanges: [] })
    const { container } = render(<ActivityTimeline activities={[activity(), older]} />)
    const entries = Array.from((screen.getByRole('table') as HTMLTableElement).tBodies)
    expect(screen.getAllByRole('columnheader').map(header => header.textContent).filter(Boolean)).toEqual(['Actor', 'Activity', 'Action', 'Date'])
    expect(within(entries[0]).getByText('Updated', { exact: true })).toBeInTheDocument()
    expect(entries).toHaveLength(2)
    expect(screen.queryByText('Old title')).not.toBeInTheDocument()
    const row = within(entries[0]).getByRole('button')
    expect(row).toHaveAttribute('aria-expanded', 'false')
    fireEvent.click(row)
    expect(row).toHaveAttribute('aria-expanded', 'true')
    const comparison = within(entries[0]).getByText('Old title').closest('.activity-comparison')!
    expect(within(comparison).getByText('Before')).toBeInTheDocument()
    expect(within(comparison).getByText('After')).toBeInTheDocument()
    expect(within(entries[0]).getByText('Old title')).toBeInTheDocument()
    expect(within(entries[0]).getByText('Historical status')).toBeInTheDocument()
    expect(within(entries[0]).getByText('Done at the time')).toBeInTheDocument()
    expect(within(entries[0]).getByText('<script>alert(1)</script>')).toBeInTheDocument()
    expect(container.querySelector('script')).toBeNull()
    expect(within(entries[0]).getByText('Current actor name')).toBeInTheDocument()
    expect(within(entries[0]).getByText('Task Updated')).toBeInTheDocument()
    expect(entries[0].querySelector('time')).toHaveTextContent(new Date(page.items[0].occurredAt).toLocaleString())
    expect(entries[0].querySelector('time')).toHaveAttribute('datetime', page.items[0].occurredAt)
    expect(entries[1].querySelector('dl')).toBeNull()
    fireEvent.click(row)
    expect(row).toHaveAttribute('aria-expanded', 'false')
    expect(screen.queryByText('Old title')).not.toBeInTheDocument()
    fireEvent.click(within(entries[1]).getByText('Current actor name'))
    expect(within(entries[1]).getByText('No field changes were recorded for this activity.')).toBeInTheDocument()
  })

  it('renders system, deleted users, membership and ownership context without altering empty or null values', () => {
    render(<ActivityTimeline activities={[
      activity({ id: 'system', actor: { userId: null, displayName: 'System', email: null }, fieldChanges: [] }),
      activity({ id: 'deleted', actor: { userId: 'gone', displayName: 'Deleted User', email: null },
        affectedMember: { userId: 'member', displayName: 'Current member', email: null },
        previousOwner: { userId: 'old', displayName: 'Former owner', email: null },
        newOwner: { userId: 'new', displayName: 'New owner', email: null },
        fieldChanges: [{ fieldName: 'Description', oldValue: null, newValue: '', oldValueLabel: null, newValueLabel: null }],
      }),
    ]} />)
    expect(screen.getByText('System')).toBeInTheDocument()
    expect(screen.getByText('Deleted User')).toBeInTheDocument()
    fireEvent.click(screen.getAllByRole('button')[1])
    expect(screen.getByText('Member: Current member')).toBeInTheDocument()
    expect(screen.getByText('Previous owner: Former owner')).toBeInTheDocument()
    expect(screen.getByText('New owner: New owner')).toBeInTheDocument()
    expect(screen.getByText('Not set')).toBeInTheDocument()
    expect(document.querySelectorAll('.activity-value')[1]).toHaveTextContent('')
  })
})

describe('Activity history modal', () => {
  it.each([
    [{ type: 'project', projectId: 'project' }, '/projects/project/activities'],
    [{ type: 'board', projectId: 'project', boardId: 'board' }, '/projects/project/boards/board/activities'],
    [{ type: 'task', boardId: 'board', taskId: 'task' }, '/boards/board/tasks/task/activities'],
  ] as const)('loads the selected scope on every open: %j', async (resource, path) => {
    open(resource)
    await expandFirstActivity()
    expect(screen.getByText('Old title')).toBeInTheDocument()
    expect(getActivities).toHaveBeenLastCalledWith(path, null)
    fireEvent.click(screen.getByRole('button', { name: 'Close activity history' }))
    expect(screen.getByRole('button', { name: `View ${resource.type} activity history` })).toHaveFocus()
    vi.mocked(getActivities).mockResolvedValue({ items: [], hasMore: false, nextCursor: null })
    fireEvent.click(screen.getByRole('button', { name: `View ${resource.type} activity history` }))
    await screen.findByText('No activity yet.')
    expect(getActivities).toHaveBeenCalledTimes(2)
    expect(screen.queryByText('Old title')).not.toBeInTheDocument()
  })

  it('keeps the modal, close control and focus stable through delayed initial failure and retry', async () => {
    const first = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(first.promise)
    open()
    const dialog = screen.getByRole('dialog', { name: 'Activity History' })
    const close = screen.getByRole('button', { name: 'Close activity history' })
    expect(close).toHaveFocus()
    expect(screen.getByRole('status')).toHaveTextContent('Loading activity')
    await act(async () => first.reject(new Error('Offline')))
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    const retryRequest = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(retryRequest.promise)
    const retry = screen.getByRole('button', { name: 'Retry' })
    fireEvent.click(retry)
    expect(retry).toBeDisabled()
    expect(screen.getByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    expect(screen.getByRole('dialog')).toBe(dialog)
    expect(screen.getByRole('button', { name: 'Close activity history' })).toBe(close)
    expect(close).toHaveFocus()
    await act(async () => retryRequest.resolve(page))
    await expandFirstActivity()
    expect(screen.getByText('Old title')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('retains loaded entries while paging and retries the same failed cursor without duplicating records', async () => {
    vi.mocked(getActivities).mockResolvedValueOnce({ ...page, hasMore: true, nextCursor: 'opaque+/cursor' })
    open()
    await expandFirstActivity()
    expect(screen.getByText('Old title')).toBeInTheDocument()
    const next = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(next.promise)
    const entry = (screen.getByRole('table') as HTMLTableElement).tBodies[0]
    const more = screen.getByRole('button', { name: 'Load more' })
    more.focus()
    fireEvent.click(more)
    await waitFor(() => expect(more).toBeDisabled())
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    expect(within(entry).getByRole('button')).toHaveAttribute('aria-expanded', 'true')
    expect(within(entry).getByText('Old title')).toBeInTheDocument()
    expect(more).toHaveFocus()
    await act(async () => next.reject(new Error('Offline')))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    const retryRequest = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(retryRequest.promise)
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDisabled()
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    await act(async () => retryRequest.resolve({ items: [activity({ id: 'older', fieldChanges: [] })], hasMore: false, nextCursor: null }))
    expect(Array.from((screen.getByRole('table') as HTMLTableElement).tBodies)).toHaveLength(2)
    expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', 'opaque+/cursor')
    expect(screen.queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument()
  })

  it('keeps the modal and expanded details open when the backdrop is clicked', async () => {
    open()
    const row = await expandFirstActivity()
    const dialog = screen.getByRole('dialog', { name: 'Activity History' })
    const backdrop = dialog.parentElement!
    fireEvent.mouseDown(backdrop)
    fireEvent.mouseUp(backdrop)
    fireEvent.click(backdrop)
    expect(screen.getByRole('dialog')).toBe(dialog)
    expect(row).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByText('Old title')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Close activity history' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('ignores late responses from a closed session and prevents Escape from closing the underlying drawer', async () => {
    const pending = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(pending.promise)
    const drawerEscape = vi.fn()
    document.addEventListener('keydown', drawerEscape)
    open()
    await waitFor(() => expect(getActivities).toHaveBeenCalledOnce())
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(drawerEscape).not.toHaveBeenCalled()
    document.removeEventListener('keydown', drawerEscape)
    vi.mocked(getActivities).mockResolvedValueOnce({ items: [], hasMore: false, nextCursor: null })
    fireEvent.click(screen.getByRole('button', { name: 'View project activity history' }))
    await screen.findByText('No activity yet.')
    await act(async () => pending.resolve(page))
    expect(screen.queryByText('Old title')).not.toBeInTheDocument()
    const close = screen.getByRole('button', { name: 'Close activity history' })
    fireEvent.keyDown(close, { key: 'Tab' })
    expect(close).toHaveFocus()
    fireEvent.keyDown(close, { key: 'Tab', shiftKey: true })
    expect(close).toHaveFocus()
  })
})
