import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { TaskCompletionTimelineSection } from '@app/routes/pages/TaskCompletionTimelineSection'
import { getTaskCompletionTimeline } from '@app/routes/pages/userDashboardApi'
import type { TimelineData, TimelineRange } from '@app/lib/timeline'
import '@app/app/App.css'

afterEach(() => vi.unstubAllGlobals())

const monthly: TimelineData = {
  range: 'CurrentYear',
  periods: [{ periodStart: '2026-01-01', count: 5 }, { periodStart: '2026-02-01', count: 0 }],
}
function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}
function openData() {
  const dialog = document.querySelector('dialog')!
  // Native dialog focus trapping and Escape handling are provided by the browser.
  Object.assign(dialog, {
    showModal() { dialog.setAttribute('open', '') },
    close() { dialog.removeAttribute('open') },
  })
  fireEvent.click(screen.getByRole('button', { name: 'View Data' }))
  return screen.getByRole('dialog', { name: 'Task Completion Timeline data' })
}
function periodLabel(range: TimelineRange, date: string) {
  const options = {
    Last30Days: { month: 'short', day: 'numeric', year: 'numeric' },
    CurrentYear: { month: 'long', year: 'numeric' },
    Past5Years: { year: 'numeric' },
  } satisfies Record<TimelineRange, Intl.DateTimeFormatOptions>
  return new Intl.DateTimeFormat(undefined, { ...options[range], timeZone: 'UTC' }).format(new Date(`${date}T00:00:00Z`))
}

it('keeps the chart spinner visible during requests and hides it after success or failure', async () => {
  const initial = Promise.withResolvers<Response>()
  const daily = Promise.withResolvers<Response>()
  const fetcher = vi.fn().mockReturnValueOnce(initial.promise).mockReturnValueOnce(daily.promise)
  vi.stubGlobal('fetch', fetcher)
  const { container } = render(<TaskCompletionTimelineSection />)
  const spinner = container.querySelector('.admin-history-heading .state-spinner')!
  expect(getComputedStyle(spinner).visibility).toBe('visible')
  expect(spinner).toBeVisible()
  expect(screen.getByText('Showing Current Year (UTC)')).not.toBeVisible()

  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(1))
  await act(() => initial.resolve(json(monthly)))
  expect(getComputedStyle(spinner).visibility).toBe('hidden')

  fireEvent.change(screen.getByRole('combobox'), { target: { value: 'Last30Days' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  expect(container.querySelector('.admin-history-heading .state-spinner')).toBe(spinner)
  expect(getComputedStyle(spinner).visibility).toBe('visible')
  expect(screen.getByText('Showing Current Year (UTC)')).toBeVisible()
  await act(() => daily.resolve(json({}, 500)))
  expect(getComputedStyle(spinner).visibility).toBe('hidden')
  expect(screen.getByRole('alert')).toBeVisible()
})

it.each(['Last30Days', 'CurrentYear', 'Past5Years'] as const)('reads the existing endpoint unchanged for %s', async range => {
  const data = { ...monthly, range }
  const fetcher = vi.fn<typeof fetch>().mockResolvedValue(json(data))
  vi.stubGlobal('fetch', fetcher)
  expect(await getTaskCompletionTimeline(range)).toEqual(data)
  expect(fetcher).toHaveBeenCalledWith(
    `https://localhost:7195/api/me/dashboard/tasks/completion-history?range=${range}`,
    expect.objectContaining({ method: 'GET' }),
  )
})

it('defaults to Current Year and renders chronological API values, tooltips, and an accessible table', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(monthly)))
  render(<TaskCompletionTimelineSection />)
  expect(screen.getByRole('combobox', { name: 'Date range' })).toHaveValue('CurrentYear')
  await waitFor(() => expect(screen.getByRole('button', { name: 'View Data' })).toBeEnabled())
  const drawer = openData()
  const table = within(drawer).getByRole('table', { name: 'Current Year currently completed tasks (UTC)' })
  const labels = monthly.periods.map(p => periodLabel('CurrentYear', p.periodStart))
  expect(within(table).getAllByRole('row').slice(1).map(row => row.textContent)).toEqual([`${labels[0]}5`, `${labels[1]}0`])
  expect(Array.from(document.querySelectorAll('svg rect title'), title => title.textContent)).toEqual([
    `${labels[0]} · 5 completed tasks`, `${labels[1]} · 0 completed tasks`,
  ])
  expect(document.querySelector('svg polyline')).toBeInTheDocument()
  expect(screen.queryByText(/historical/i)).not.toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'View Data' })).toHaveFocus()
  fireEvent.click(within(drawer).getByRole('button', { name: 'Close chart data' }))
  expect(drawer).not.toHaveAttribute('open')
})

it.each([
  ['Last30Days', '2025-12-31', 'Last 30 Days'],
  ['Past5Years', '2022-01-01', 'Past 5 Years'],
] as const)('switches to %s and formats the server period in UTC without regrouping', async (range, periodStart, caption) => {
  const fetcher = vi.fn().mockResolvedValueOnce(json(monthly)).mockResolvedValueOnce(json({ range, periods: [{ periodStart, count: 1 }] }))
  vi.stubGlobal('fetch', fetcher)
  render(<TaskCompletionTimelineSection />)
  await screen.findByRole('button', { name: 'View Data' })
  fireEvent.change(screen.getByRole('combobox'), { target: { value: range } })
  await screen.findByText(`Showing ${caption} (UTC)`)
  const drawer = openData()
  expect(within(drawer).getByRole('row', { name: `${periodLabel(range, periodStart)} 1` })).toBeVisible()
  expect(document.querySelector('svg rect title')).toHaveTextContent(`${periodLabel(range, periodStart)} · 1 completed task`)
  expect(fetcher).toHaveBeenCalledTimes(2)
})

it('keeps every zero period visible for an empty result without showing an error', async () => {
  const data = { ...monthly, periods: Array.from({ length: 12 }, (_, month) => ({ periodStart: `2026-${String(month + 1).padStart(2, '0')}-01`, count: 0 })) }
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(data)))
  render(<TaskCompletionTimelineSection />)
  await screen.findByRole('button', { name: 'View Data' })
  const drawer = openData()
  expect(within(drawer).getAllByRole('row')).toHaveLength(13)
  expect(within(drawer).getAllByRole('cell').map(cell => cell.textContent)).toEqual(Array(12).fill('0'))
  expect(document.querySelectorAll('svg circle')).toHaveLength(12)
  expect(document.querySelector('svg polyline')?.getAttribute('points')).not.toMatch(/NaN|Infinity/)
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

it.each([false, true])('keeps content and focus during delayed range changes and ignores stale responses (failure: %s)', async staleFailure => {
  const stale = Promise.withResolvers<Response>()
  const current = Promise.withResolvers<Response>()
  const fetcher = vi.fn().mockResolvedValueOnce(json(monthly)).mockReturnValueOnce(stale.promise).mockReturnValueOnce(current.promise)
  vi.stubGlobal('fetch', fetcher)
  render(<TaskCompletionTimelineSection />)
  await screen.findByRole('button', { name: 'View Data' })
  const drawer = openData()
  const table = within(drawer).getByRole('table')
  const plot = document.querySelector('svg')
  fireEvent.click(within(drawer).getByRole('button', { name: 'Close chart data' }))
  const select = screen.getByRole('combobox')
  select.focus()
  fireEvent.change(select, { target: { value: 'Last30Days' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  expect(document.querySelector('svg')).toBe(plot)
  expect(screen.getByText('Showing Current Year (UTC)')).toBeInTheDocument()
  expect(select).toHaveFocus()
  expect(screen.getByRole('button', { name: 'View Data' })).toBeEnabled()
  fireEvent.change(select, { target: { value: 'Past5Years' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3))
  await act(() => current.resolve(json({ range: 'Past5Years', periods: [{ periodStart: '2022-01-01', count: 7 }] })))
  await act(() => stale.resolve(staleFailure ? json({}, 500) : json({ range: 'Last30Days', periods: [{ periodStart: '2026-01-01', count: 99 }] })))
  fireEvent.click(screen.getByRole('button', { name: 'View Data' }))
  expect(within(drawer).getByRole('table')).toBe(table)
  expect(within(table).getByRole('row', { name: '2022 7' })).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(document.querySelector('svg')).toBe(plot)
})

it('preserves previous data and the error during a delayed retry, then restores focus', async () => {
  const retry = Promise.withResolvers<Response>()
  const fetcher = vi.fn().mockResolvedValueOnce(json(monthly)).mockResolvedValueOnce(json({}, 500)).mockReturnValueOnce(retry.promise)
  vi.stubGlobal('fetch', fetcher)
  render(<TaskCompletionTimelineSection />)
  await screen.findByRole('button', { name: 'View Data' })
  const plot = document.querySelector('svg')
  fireEvent.change(screen.getByRole('combobox'), { target: { value: 'Last30Days' } })
  const alert = await screen.findByRole('alert')
  expect(alert).toHaveTextContent('Unable to load task completion timeline for Last 30 Days')
  screen.getByRole('button', { name: 'Try again' }).focus()
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3))
  expect(alert).toBeInTheDocument()
  expect(document.querySelector('svg')).toBe(plot)
  await act(() => retry.resolve(json({ range: 'Last30Days', periods: [{ periodStart: '2026-01-01', count: 0 }] })))
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(screen.getByRole('combobox')).toHaveFocus()
  expect(document.querySelector('svg')).toBe(plot)
})

it('recovers from initial failure without removing the date selector', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(json({}, 500)).mockResolvedValueOnce(json(monthly))
  vi.stubGlobal('fetch', fetcher)
  render(<TaskCompletionTimelineSection />)
  const select = screen.getByRole('combobox')
  await screen.findByRole('alert')
  screen.getByRole('button', { name: 'Try again' }).focus()
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  await screen.findByRole('button', { name: 'View Data' })
  expect(screen.getByRole('combobox')).toBe(select)
  expect(select).toHaveFocus()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

it('hides data and closes its drawer when access is denied', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(json(monthly)).mockResolvedValueOnce(json({}, 403))
  vi.stubGlobal('fetch', fetcher)
  render(<TaskCompletionTimelineSection />)
  await screen.findByRole('button', { name: 'View Data' })
  openData()
  fireEvent.change(screen.getByRole('combobox'), { target: { value: 'Last30Days' } })
  await screen.findByRole('alert')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(document.querySelector('svg')).not.toBeInTheDocument()
  expect(screen.getByRole('combobox')).toHaveFocus()
})
