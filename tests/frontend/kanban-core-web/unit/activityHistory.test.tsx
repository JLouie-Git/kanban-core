import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ActivityHistoryAction, ActivityTimeline } from '@app/activities/ActivityHistory'
import { getActivities, type AccountActivity, type Activity, type ActivityPage, type ActivityResource } from '@app/activities/activitiesApi'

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
const accountProfileChange: AccountActivity = {
  id: 'account-profile-change',
  userId: 'account-user',
  eventType: 'UserAccountProfileUpdated',
  action: 'Updated',
  occurredAt: '2026-11-01T16:30:00Z',
  actor: { userId: 'account-user', displayName: 'Current display name', email: 'account@example.test' },
  fieldChanges: [{
    fieldName: 'DisplayName', oldValue: 'Recorded old name', newValue: 'Recorded new name',
    oldValueLabel: null, newValueLabel: null,
  }],
}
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

function selectDateTime(label: string, value: string) {
  const [date, time] = value.split('T')
  const [hour, minute] = time.split(':')
  const trigger = screen.getByLabelText(label)
  if (trigger.getAttribute('aria-expanded') !== 'true') fireEvent.click(trigger)
  const picker = within(screen.getByRole('dialog', { name: `${label} selection` }))
  fireEvent.change(picker.getByLabelText('Date'), { target: { value: date } })
  fireEvent.click(picker.getByRole('combobox', { name: 'Hour' }))
  fireEvent.click(picker.getByRole('option', { name: String(Number(hour) % 12 || 12), exact: true }))
  fireEvent.click(picker.getByRole('combobox', { name: 'Minute' }))
  fireEvent.click(picker.getByRole('option', { name: minute, exact: true }))
  fireEvent.click(picker.getByRole('combobox', { name: 'AM/PM' }))
  fireEvent.click(picker.getByRole('option', { name: Number(hour) < 12 ? 'AM' : 'PM', exact: true }))
  fireEvent.click(picker.getByRole('button', { name: 'Done' }))
}

const originalTimezoneEnvironment = process.env.TZ
const originalTimezone = originalTimezoneEnvironment ?? Intl.DateTimeFormat().resolvedOptions().timeZone
beforeEach(() => { vi.resetAllMocks(); vi.mocked(getActivities).mockResolvedValue(page) })
afterEach(() => {
  vi.unstubAllEnvs()
  // On Windows, deleting TZ alone does not reset Node's cached local timezone.
  process.env.TZ = originalTimezone
  if (originalTimezoneEnvironment === undefined) delete process.env.TZ
})

describe('Account activity history', () => {
  it('shows the email once when it is the actor’s only label', async () => {
    const email = 'email-only@example.test'
    vi.mocked(getActivities).mockResolvedValueOnce({
      items: [{ ...accountProfileChange, actor: { userId: 'email-only', displayName: email, email } }],
      hasMore: false,
      nextCursor: null,
    })
    open({ type: 'account' })
    await screen.findByRole('button', { name: /User Account Profile Updated/ })
    fireEvent.click(screen.getByRole('combobox', { name: 'Actor' }))
    expect(screen.getByRole('option', { name: email, exact: true })).toBeInTheDocument()
  })

  it('shows recorded names and hides values on password events', async () => {
    vi.mocked(getActivities).mockResolvedValueOnce({
      items: [accountProfileChange, {
        ...accountProfileChange,
        id: 'password-change',
        eventType: 'UserAccountPasswordChanged',
        fieldChanges: [{
          fieldName: 'PasswordHash', oldValue: 'old-secret', newValue: 'new-secret',
          oldValueLabel: null, newValueLabel: null,
        }],
      }],
      hasMore: false,
      nextCursor: null,
    })
    open({ type: 'account' })
    fireEvent.click(await screen.findByRole('button', { name: /User Account Profile Updated/ }))
    expect(within(screen.getByRole('region', { name: 'Before' })).getByText('Recorded old name')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'After' })).getByText('Recorded new name')).toBeInTheDocument()
    expect(screen.getAllByText('Current display name')).toHaveLength(2)
    fireEvent.click(screen.getByRole('button', { name: /User Account Password Changed/ }))
    expect(screen.getByText('No field changes were recorded for this activity.')).toBeInTheDocument()
    expect(screen.queryByText(/old-secret|new-secret|Password Hash/)).not.toBeInTheDocument()
  })

  it('filters by actor, event, and date, then retries a delayed page without replacing the visible row', async () => {
    vi.stubEnv('TZ', 'UTC')
    const accountPage = { items: [accountProfileChange], hasMore: true, nextCursor: 'account-cursor' }
    vi.mocked(getActivities).mockResolvedValue(accountPage)
    open({ type: 'account' })
    await screen.findByRole('button', { name: /User Account Profile Updated/ })
    fireEvent.click(screen.getByRole('combobox', { name: 'Actor' }))
    fireEvent.click(screen.getByRole('option', { name: 'Current display name (account@example.test)' }))
    const eventType = screen.getByRole('combobox', { name: 'Event type' })
    fireEvent.click(eventType)
    expect(screen.queryByRole('option', { name: 'Project Updated' })).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('option', { name: 'User Account Profile Updated' }))
    selectDateTime('Start (inclusive)', '2026-11-01T16:00')
    selectDateTime('End (exclusive)', '2026-11-01T18:30')
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    const filters = {
      actorUserId: 'account-user',
      eventType: 'UserAccountProfileUpdated',
      startAt: '2026-11-01T16:00:00.000Z',
      endAt: '2026-11-01T18:30:00.000Z',
    }
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/me/activities', null, filters))
    const entry = await screen.findByRole('button', { name: /User Account Profile Updated/ })
    fireEvent.click(entry)
    const more = screen.getByRole('button', { name: 'Load more' })
    await waitFor(() => expect(more).toHaveAttribute('aria-disabled', 'false'))
    const next = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(next.promise)
    more.focus()
    fireEvent.click(more)
    expect(more).toHaveAttribute('aria-disabled', 'true')
    expect(entry).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByText('Recorded old name')).toBeInTheDocument()
    await act(async () => next.reject(new Error('Offline')))
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    expect(screen.getByRole('button', { name: 'Retry' })).toBe(more)
    expect(more).toHaveFocus()

    vi.mocked(getActivities).mockResolvedValueOnce({
      items: [{ ...accountProfileChange, id: 'older-account-change', occurredAt: '2026-11-01T16:10:00Z' }],
      hasMore: false,
      nextCursor: null,
    })
    fireEvent.click(more)
    const entries = () => screen.getAllByRole('button', { name: /User Account Profile Updated/ })
    await waitFor(() => expect(entries()).toHaveLength(2))
    expect(entries()[0]).toBe(entry)
    expect(entry).toHaveAttribute('aria-expanded', 'true')
    expect(getActivities).toHaveBeenLastCalledWith('/me/activities', 'account-cursor', filters)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})

describe('Activity timeline', () => {
  it.each(['Grace Hopper', 'grace-login', 'grace@example.com', 'Deleted User'])(
    'shows the resolved membership user label %s instead of their raw ID', label => {
      render(<ActivityTimeline activities={[activity({
        eventType: 'MembershipAdded', entityType: 'ProjectMember', action: 'Created',
        entity: { id: 'raw-member-id', name: null, description: null },
        affectedMember: { userId: 'raw-member-id', displayName: label, email: 'grace@example.com' },
      })]} />)
      expect(screen.getByText(label)).toBeInTheDocument()
      expect(screen.getByRole('button', { name: `Membership Added: ${label}` })).toBeInTheDocument()
      expect(screen.queryByText('raw-member-id')).not.toBeInTheDocument()
    },
  )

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
    const before = within(comparison).getByRole('region', { name: 'Before' })
    const after = within(comparison).getByRole('region', { name: 'After' })
    expect(within(before).getByText('Title')).toBeInTheDocument()
    expect(within(before).getByText('Status Id')).toBeInTheDocument()
    expect(within(before).getByText('Old title')).toBeInTheDocument()
    expect(within(before).getByText('Historical status')).toBeInTheDocument()
    expect(within(after).getByText('Title')).toBeInTheDocument()
    expect(within(after).getByText('Status Id')).toBeInTheDocument()
    expect(within(after).getByText('Done at the time')).toBeInTheDocument()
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
    { timezone: 'Asia/Kathmandu', start: '2026-11-03T09:00', end: '2026-11-03T09:30',
      startAt: '2026-11-03T03:00:00.000Z', endAt: '2026-11-03T04:00:00.000Z', adjusted: true },
    { timezone: 'Asia/Kathmandu', start: '2026-11-03T00:00', end: '2026-11-03T00:30',
      startAt: '2026-11-02T18:00:00.000Z', endAt: '2026-11-02T19:00:00.000Z', adjusted: true },
    { timezone: 'Asia/Kolkata', start: '2026-11-03T09:00', end: '2026-11-03T09:30',
      startAt: '2026-11-03T03:30:00.000Z', endAt: '2026-11-03T04:00:00.000Z', adjusted: false },
  ])('converts date bounds in $timezone starting $start to supported API intervals', async ({ timezone, start, end, startAt, endAt, adjusted }) => {
    vi.stubEnv('TZ', timezone)
    open()
    await expandFirstActivity()
    selectDateTime('Start (inclusive)', start)
    selectDateTime('End (exclusive)', end)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, {
      startAt, endAt,
    }))
    if (adjusted) {
      const notice = screen.getByText(/Effective local range:/)
      expect(notice).toHaveTextContent(new Date(startAt).toLocaleString())
      expect(notice).toHaveTextContent(new Date(endAt).toLocaleString())
    } else {
      expect(screen.queryByText(/Effective local range:/)).not.toBeInTheDocument()
    }
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Clear', exact: true }))
    expect(screen.queryByText(/Effective local range:/)).not.toBeInTheDocument()
  })

  it.each(['09:00', '08:30'])('rejects equal or reversed local bounds ending %s before rounding', async end => {
    vi.stubEnv('TZ', 'Asia/Kathmandu')
    open()
    await expandFirstActivity()
    selectDateTime('Start (inclusive)', '2026-11-03T09:00')
    selectDateTime('End (exclusive)', `2026-11-03T${end}`)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Start must be earlier than end.')
    expect(getActivities).toHaveBeenCalledOnce()
  })

  it('searches event labels without loading activities until a selected event is applied', async () => {
    open()
    await expandFirstActivity()
    const eventType = screen.getByRole('combobox', { name: 'Event type' })
    eventType.focus()
    fireEvent.change(eventType, { target: { value: 'tAsK Upd' } })
    const options = within(screen.getByRole('listbox', { name: 'Event type options' }))
    expect(options.getAllByRole('option')).toHaveLength(1)
    expect(options.getByRole('option', { name: 'Task Updated' })).toBeInTheDocument()
    expect(eventType).toHaveFocus()
    expect(getActivities).toHaveBeenCalledOnce()
    fireEvent.keyDown(eventType, { key: 'Enter' })
    expect(eventType).toHaveValue('Task Updated')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    expect(getActivities).toHaveBeenCalledOnce()
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { eventType: 'TaskUpdated' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply' })).toBeEnabled())
    fireEvent.change(eventType, { target: { value: '' } })
    fireEvent.click(screen.getByRole('option', { name: 'All event types' }))
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, {}))
  })

  it('handles unmatched event searches and restores the selection on Escape or blur', async () => {
    open()
    await expandFirstActivity()
    const eventType = screen.getByRole('combobox', { name: 'Event type' })
    eventType.focus()
    fireEvent.change(eventType, { target: { value: 'unknown event' } })
    expect(screen.getByText('No matching event types.')).toBeInTheDocument()
    fireEvent.keyDown(eventType, { key: 'ArrowDown' })
    fireEvent.keyDown(eventType, { key: 'Enter' })
    expect(eventType).not.toHaveAttribute('aria-activedescendant')
    expect(getActivities).toHaveBeenCalledOnce()
    fireEvent.keyDown(eventType, { key: 'Escape' })
    expect(eventType).toHaveValue('All event types')
    expect(screen.getByRole('dialog', { name: 'Activity History' })).toBeInTheDocument()
    fireEvent.change(eventType, { target: { value: 'MembershipRoleChanged' } })
    expect(screen.getByRole('option', { name: 'Membership Role Changed' })).toBeInTheDocument()
    act(() => screen.getByLabelText('Actor').focus())
    expect(eventType).toHaveValue('All event types')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
  })

  it.each(['00:30', '12:30', '23:00'])('converts the 12-hour time selection %s into the correct API timestamp', async time => {
    open()
    await expandFirstActivity()
    const localTime = `2026-11-01T${time}`
    selectDateTime('Start (inclusive)', localTime)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { startAt: new Date(localTime).toISOString() }))
  })

  it('keeps the combined date field and closes its popup with Escape without closing history', async () => {
    open()
    await expandFirstActivity()
    const start = screen.getByLabelText('Start (inclusive)')
    start.focus()
    fireEvent.keyDown(start, { key: 'Enter' })
    const picker = within(screen.getByRole('dialog', { name: 'Start (inclusive) selection' }))
    const date = picker.getByLabelText('Date')
    expect(date).toHaveFocus()
    fireEvent.keyDown(date, { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: 'Start (inclusive) selection' })).not.toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: 'Activity History' })).toBeInTheDocument()
    expect(start).toHaveFocus()
    expect(getActivities).toHaveBeenCalledOnce()
  })

  it('selects actor suggestions by ID and supports keyboard navigation in styled event menus', async () => {
    open()
    await expandFirstActivity()
    const actor = screen.getByRole('combobox', { name: 'Actor' })
    fireEvent.click(actor)
    expect(actor).toHaveAttribute('aria-expanded', 'true')
    fireEvent.click(screen.getByRole('option', { name: 'Current actor name (user)' }))
    expect(actor).toHaveValue('Current actor name')
    expect(actor).toHaveAttribute('aria-expanded', 'false')
    const eventType = screen.getByRole('combobox', { name: 'Event type' })
    eventType.focus()
    fireEvent.keyDown(eventType, { key: 'ArrowDown' })
    fireEvent.keyDown(eventType, { key: 'End' })
    fireEvent.keyDown(eventType, { key: 'Enter' })
    expect(eventType).toHaveValue('Membership Deactivated')
    expect(eventType).toHaveFocus()
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { actorUserId: 'user', eventType: 'MembershipDeactivated' }))
  })

  it('closes a dropdown with Escape before closing the modal and closes it when focus leaves', async () => {
    open()
    await expandFirstActivity()
    const actor = screen.getByRole('combobox', { name: 'Actor' })
    actor.focus()
    fireEvent.click(actor)
    fireEvent.keyDown(actor, { key: 'Escape' })
    expect(actor).toHaveAttribute('aria-expanded', 'false')
    expect(screen.getByRole('dialog')).toBeInTheDocument()
    fireEvent.click(actor)
    act(() => screen.getByLabelText('Event type').focus())
    expect(actor).toHaveAttribute('aria-expanded', 'false')
    fireEvent.keyDown(screen.getByLabelText('Event type'), { key: 'Escape' })
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('clears pending selections during the initial load without requesting the same page twice', async () => {
    const initial = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(initial.promise)
    open()
    await waitFor(() => expect(getActivities).toHaveBeenCalledOnce())
    fireEvent.change(screen.getByLabelText('Actor'), { target: { value: 'system' } })
    fireEvent.click(screen.getByRole('button', { name: 'Clear' }))
    expect(screen.getByLabelText('Actor')).toHaveValue('')
    expect(getActivities).toHaveBeenCalledOnce()
    await act(async () => initial.resolve(page))
    expect(screen.getByText('Historical task title')).toBeInTheDocument()
  })

  it.each([
    ['Actor', 'user', { actorUserId: 'user' }],
    ['Actor', 'system', { systemOnly: true }],
    ['Event type', 'TaskMoved', { eventType: 'TaskMoved' }],
    ['Start (inclusive)', '2026-11-01T09:30', { startAt: new Date('2026-11-01T09:30').toISOString() }],
    ['End (exclusive)', '2026-11-02T10:00', { endAt: new Date('2026-11-02T10:00').toISOString() }],
  ])('applies %s independently using the API and only after Apply', async (label, value, filters) => {
    open({ type: 'task', boardId: 'board', taskId: 'task' })
    await expandFirstActivity()
    if (label === 'Event type') {
      fireEvent.click(screen.getByLabelText(label))
      fireEvent.click(screen.getByRole('option', { name: 'Task Moved' }))
    } else if (label.startsWith('Start') || label.startsWith('End')) {
      selectDateTime(label, value)
    } else {
      fireEvent.change(screen.getByLabelText(label), { target: { value } })
    }
    expect(getActivities).toHaveBeenCalledTimes(1)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/boards/board/tasks/task/activities', null, filters))
  })

  it('combines filters, preserves applied filters while paging, and clears both filters and pagination', async () => {
    vi.mocked(getActivities).mockResolvedValue({ ...page, hasMore: true, nextCursor: 'first-cursor' })
    open()
    await expandFirstActivity()
    fireEvent.change(screen.getByLabelText('Actor'), { target: { value: 'user' } })
    fireEvent.click(screen.getByLabelText('Event type'))
    fireEvent.click(screen.getByRole('option', { name: 'Task Updated' }))
    selectDateTime('Start (inclusive)', '2026-11-01T09:30')
    selectDateTime('End (exclusive)', '2026-11-02T10:00')
    const filters = { actorUserId: 'user', eventType: 'TaskUpdated', startAt: new Date('2026-11-01T09:30').toISOString(), endAt: new Date('2026-11-02T10:00').toISOString() }
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, filters))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load more' })).toHaveAttribute('aria-disabled', 'false'))
    // Editing the next selection must not alter the applied cursor's filters.
    fireEvent.change(screen.getByLabelText('Actor'), { target: { value: 'system' } })
    const next = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(next.promise)
    const more = screen.getByRole('button', { name: 'Load more' })
    act(() => { fireEvent.click(more); fireEvent.click(more) })
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(3))
    expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', 'first-cursor', filters)
    await act(async () => next.resolve({ items: [activity({ id: 'older' })], hasMore: true, nextCursor: 'second-cursor' }))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(2)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { systemOnly: true, eventType: filters.eventType, startAt: filters.startAt, endAt: filters.endAt }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply' })).toBeEnabled())
    const cleared = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(cleared.promise)
    fireEvent.click(screen.getByRole('button', { name: 'Clear' }))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(1)
    expect(screen.getByLabelText('Actor')).toHaveValue('')
    expect(screen.getByLabelText('Event type')).toHaveValue('All event types')
    expect(screen.getByLabelText('Start (inclusive)')).toHaveValue('')
    expect(screen.getByLabelText('End (exclusive)')).toHaveValue('')
    await waitFor(() => expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, {}))
    await act(async () => cleared.resolve(page))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(1)
  })

  it('discards stale pages and failures when applying new filters during pagination', async () => {
    vi.mocked(getActivities).mockResolvedValueOnce({ ...page, hasMore: true, nextCursor: 'old-cursor' })
    open()
    await expandFirstActivity()
    const older = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(older.promise)
    fireEvent.click(screen.getByRole('button', { name: 'Load more' }))
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(2))
    const filtered = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(filtered.promise)
    fireEvent.change(screen.getByLabelText('Actor'), { target: { value: 'system' } })
    const apply = screen.getByRole('button', { name: 'Apply' })
    act(() => { fireEvent.click(apply); fireEvent.click(apply) })
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(3))
    expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { systemOnly: true })
    await act(async () => older.resolve({ items: [activity({ id: 'stale' })], hasMore: false, nextCursor: null }))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(1)
    expect(screen.getByRole('status')).toHaveTextContent('Loading activity')
    await act(async () => filtered.resolve({ items: [], hasMore: false, nextCursor: null }))
    expect(screen.getByText('No activities match these filters.')).toBeInTheDocument()
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(0)
  })

  it('keeps rows, filter controls and errors stable through a delayed filter failure and retry', async () => {
    open()
    const row = await expandFirstActivity()
    const actor = screen.getByLabelText('Actor')
    fireEvent.change(actor, { target: { value: 'system' } })
    const filtered = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(filtered.promise)
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    expect(screen.getByText('Old title')).toBeInTheDocument()
    await act(async () => filtered.reject(new Error('Offline')))
    expect(screen.getByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    expect(row).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByLabelText('Actor')).toBe(actor)
    const retry = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(retry.promise)
    const retryButton = screen.getByRole('button', { name: 'Retry' })
    act(() => { fireEvent.click(retryButton); fireEvent.click(retryButton) })
    expect(retryButton).toBeDisabled()
    expect(screen.getByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(3))
    expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', null, { systemOnly: true })
    await act(async () => retry.resolve({ items: [], hasMore: false, nextCursor: null }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByText('No activities match these filters.')).toBeInTheDocument()
  })

  it('uses combined date-time fields with half-hour steps and validates ranges before requesting data', async () => {
    open()
    await expandFirstActivity()
    expect(screen.getByLabelText('Start (inclusive)')).toHaveAttribute('type', 'datetime-local')
    expect(screen.getByLabelText('Start (inclusive)')).toHaveAttribute('step', '1800')
    expect(screen.getByLabelText('End (exclusive)')).toHaveAttribute('step', '1800')
    fireEvent.click(screen.getByLabelText('Start (inclusive)'))
    const picker = within(screen.getByRole('dialog', { name: 'Start (inclusive) selection' }))
    fireEvent.change(picker.getByLabelText('Date'), { target: { value: '2026-11-01' } })
    fireEvent.click(picker.getByRole('combobox', { name: 'Minute' }))
    expect(picker.getAllByRole('option').map(option => option.textContent)).toEqual(['00', '30'])
    fireEvent.click(picker.getByRole('option', { name: '30', exact: true }))
    fireEvent.click(picker.getByRole('button', { name: 'Done' }))
    expect(getActivities).toHaveBeenCalledTimes(1)
    selectDateTime('Start (inclusive)', '2026-11-01T10:00')
    selectDateTime('End (exclusive)', '2026-11-01T09:30')
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Start must be earlier than end.')
    expect(getActivities).toHaveBeenCalledTimes(1)
  })

  it('ignores an obsolete filter failure after Clear succeeds', async () => {
    open()
    await expandFirstActivity()
    const filtered = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(filtered.promise)
    fireEvent.change(screen.getByLabelText('Actor'), { target: { value: 'system' } })
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }))
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(2))
    fireEvent.click(screen.getByRole('button', { name: 'Clear' }))
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(3))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply' })).toBeEnabled())
    await act(async () => filtered.reject(new Error('obsolete failure')))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByText('No activities match these filters.')).not.toBeInTheDocument()
    expect((screen.getByRole('table') as HTMLTableElement).tBodies).toHaveLength(1)
  })

  it.each([
    [{ type: 'project', projectId: 'project' }, '/projects/project/activities'],
    [{ type: 'board', projectId: 'project', boardId: 'board' }, '/projects/project/boards/board/activities'],
    [{ type: 'task', boardId: 'board', taskId: 'task' }, '/boards/board/tasks/task/activities'],
  ] as const)('loads the selected scope on every open: %j', async (resource, path) => {
    open(resource)
    await expandFirstActivity()
    expect(screen.getByText('Old title')).toBeInTheDocument()
    expect(getActivities).toHaveBeenLastCalledWith(path, null, {})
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
    await waitFor(() => expect(more).toHaveAttribute('aria-disabled', 'true'))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    expect(within(entry).getByRole('button')).toHaveAttribute('aria-expanded', 'true')
    expect(within(entry).getByText('Old title')).toBeInTheDocument()
    expect(more).toHaveFocus()
    await act(async () => next.reject(new Error('Offline')))
    const retryButton = screen.getByRole('button', { name: 'Retry' })
    expect(retryButton).toBe(more)
    expect(retryButton).toHaveFocus()
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    const retryRequest = deferred<ActivityPage>()
    vi.mocked(getActivities).mockReturnValueOnce(retryRequest.promise)
    act(() => { fireEvent.click(retryButton); fireEvent.click(retryButton) })
    expect(retryButton).toHaveAttribute('aria-disabled', 'true')
    expect(retryButton).toHaveFocus()
    await waitFor(() => expect(getActivities).toHaveBeenCalledTimes(3))
    expect((screen.getByRole('table') as HTMLTableElement).tBodies[0]).toBe(entry)
    await act(async () => retryRequest.resolve({ items: [activity({ id: 'older', fieldChanges: [] })], hasMore: false, nextCursor: null }))
    expect(Array.from((screen.getByRole('table') as HTMLTableElement).tBodies)).toHaveLength(2)
    expect(getActivities).toHaveBeenLastCalledWith('/projects/project/activities', 'opaque+/cursor', {})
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
    expect(screen.getByRole('button', { name: 'Clear' })).toHaveFocus()
    fireEvent.keyDown(document.activeElement!, { key: 'Tab' })
    expect(close).toHaveFocus()
  })
})
