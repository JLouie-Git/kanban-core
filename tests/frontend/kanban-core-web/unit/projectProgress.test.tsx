import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { ProjectProgressSection } from '@app/routes/pages/ProjectProgressSection'
import { ApiError } from '@app/lib/api'
import { getDefaultProgressProject, getProgressProjects, getProjectOutcomes } from '@app/routes/pages/userDashboardApi'

vi.mock('@app/routes/pages/userDashboardApi', () => ({
  getDefaultProgressProject: vi.fn(), getProgressProjects: vi.fn(), getProjectOutcomes: vi.fn(),
}))
const alpha = { projectId: 'a', name: 'Alpha' }
const beta = { projectId: 'b', name: 'Beta' }
const counts = { unfinished: 2, completed: 3, cancelled: 0, rejected: 1, totalTasks: 6 }
const pageResult = (page = 1, items = [alpha, beta]) => ({ items, pageNumber: page, pageSize: 20, totalCount: 25, totalPages: 2 })
beforeEach(() => {
  vi.mocked(getDefaultProgressProject).mockResolvedValue(alpha)
  vi.mocked(getProgressProjects).mockImplementation(async (_, page) => pageResult(page))
  vi.mocked(getProjectOutcomes).mockResolvedValue(counts)
})
afterEach(() => vi.resetAllMocks())

it('shows API counts, API-total percentages, all categories and a textual chart equivalent', async () => {
  render(<ProjectProgressSection />)
  const table = await screen.findByRole('table', { name: 'Task outcomes for Alpha' })
  expect(within(table).getAllByRole('row')).toHaveLength(5)
  expect(within(table).getByRole('row', { name: 'Unfinished 2 33.3%' })).toBeVisible()
  expect(within(table).getByRole('row', { name: 'Cancelled 0 0.0%' })).toBeVisible()
  expect(screen.getByText('Total eligible tasks:')).toHaveTextContent('6')
  expect(screen.getByRole('combobox', { name: 'Project' })).toHaveValue('Alpha')
})

it('uses the returned total rather than summing counts', async () => {
  vi.mocked(getProjectOutcomes).mockResolvedValue({ ...counts, totalTasks: 12 })
  render(<ProjectProgressSection />)
  expect(await screen.findByRole('row', { name: 'Completed 3 25.0%' })).toBeVisible()
})

it('renders zero counts and a neutral chart for a project without tasks', async () => {
  vi.mocked(getProjectOutcomes).mockResolvedValue({ unfinished: 0, completed: 0, cancelled: 0, rejected: 0, totalTasks: 0 })
  render(<ProjectProgressSection />)
  expect(await screen.findByRole('table', { name: 'Task outcomes for Alpha' })).toBeVisible()
  expect(screen.getByText('Total eligible tasks:')).toHaveTextContent('0')
  expect(screen.getAllByText('0.0%')).toHaveLength(4)
})

it('keeps selection and statistics independent of paginated server search', async () => {
  render(<ProjectProgressSection />)
  await screen.findByRole('table')
  const input = screen.getByRole('combobox', { name: 'Project' })
  fireEvent.focus(input)
  fireEvent.scroll(screen.getByRole('listbox', { name: 'Active projects' }))
  await waitFor(() => expect(getProgressProjects).toHaveBeenCalledWith('', 2))
  expect(screen.queryByRole('button', { name: /Next projects|Previous projects/ })).not.toBeInTheDocument()
  fireEvent.change(input, { target: { value: 'Beta' } })
  await waitFor(() => expect(getProgressProjects).toHaveBeenCalledWith('Beta', 1))
  expect(getProjectOutcomes).toHaveBeenCalledTimes(1)
  expect(getDefaultProgressProject).toHaveBeenCalledTimes(1)
  await waitFor(() => expect(screen.getByRole('option', { name: 'Beta' })).toHaveAttribute('aria-disabled', 'false'))
  fireEvent.keyDown(input, { key: 'ArrowDown' })
  fireEvent.keyDown(input, { key: 'ArrowDown' })
  fireEvent.keyDown(input, { key: 'Enter' })
  expect(await screen.findByRole('table', { name: 'Task outcomes for Beta' })).toBeVisible()
})

it('preserves the displayed chart during a delayed switch and ignores stale responses', async () => {
  const old = Promise.withResolvers<typeof counts>()
  vi.mocked(getProjectOutcomes).mockResolvedValueOnce(counts).mockImplementationOnce(() => old.promise).mockResolvedValue({ ...counts, totalTasks: 100 })
  render(<ProjectProgressSection />)
  const table = await screen.findByRole('table')
  fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
  await waitFor(() => expect(getProjectOutcomes).toHaveBeenCalledTimes(2))
  const input = screen.getByRole('combobox', { name: 'Project' })
  fireEvent.focus(input)
  fireEvent.click(screen.getByRole('option', { name: 'Beta' }))
  expect(table).toBeInTheDocument()
  await screen.findByRole('table', { name: 'Task outcomes for Beta' })
  await act(async () => old.resolve(counts))
  expect(screen.getByText('Total eligible tasks:')).toHaveTextContent('100')
})

it.each([403, 404, 409])('clears inaccessible or inactive selection on HTTP %s', async status => {
  vi.mocked(getProjectOutcomes).mockRejectedValue(new ApiError({ status, statusText: 'Unavailable', message: 'private details' }))
  render(<ProjectProgressSection />)
  expect(await screen.findByText(/no longer accessible or active/)).toBeVisible()
  expect(screen.getByRole('combobox', { name: 'Project' })).toHaveValue('')
  expect(screen.queryByRole('table')).not.toBeInTheDocument()
})

it('shows an empty state when no project qualifies', async () => {
  vi.mocked(getDefaultProgressProject).mockResolvedValue(null)
  vi.mocked(getProgressProjects).mockResolvedValue(pageResult(1, []))
  render(<ProjectProgressSection />)
  expect(await screen.findByText(/No eligible active projects/)).toBeVisible()
  expect(getProjectOutcomes).not.toHaveBeenCalled()
})

it('preserves chart and retry focus through a delayed failed retry', async () => {
  const retry = Promise.withResolvers<typeof counts>()
  vi.mocked(getProjectOutcomes).mockResolvedValueOnce(counts).mockRejectedValueOnce(new Error('Offline')).mockImplementationOnce(() => retry.promise)
  render(<ProjectProgressSection />)
  const table = await screen.findByRole('table')
  fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
  const button = await screen.findByRole('button', { name: 'Try again' })
  button.focus()
  fireEvent.click(button)
  expect(table).toBeInTheDocument()
  expect(screen.getByRole('heading', { name: 'Project Progress' })).toHaveFocus()
  await act(async () => retry.reject(new Error('Still offline')))
  expect(button).toHaveFocus()
  expect(table).toBeInTheDocument()
})

it('does not redisplay revoked data when choosing a replacement project', async () => {
  const replacement = Promise.withResolvers<typeof counts>()
  vi.mocked(getProjectOutcomes).mockResolvedValueOnce(counts)
    .mockRejectedValueOnce(new ApiError({ status: 409, statusText: 'Conflict', message: 'Inactive' }))
    .mockImplementationOnce(() => replacement.promise)
  render(<ProjectProgressSection />)
  await screen.findByRole('table')
  fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
  await screen.findByText(/no longer accessible or active/)
  fireEvent.focus(screen.getByRole('combobox', { name: 'Project' }))
  fireEvent.click(screen.getByRole('option', { name: 'Beta' }))
  expect(screen.queryByRole('table')).not.toBeInTheDocument()
  await act(async () => replacement.resolve(counts))
  expect(await screen.findByRole('table', { name: 'Task outcomes for Beta' })).toBeVisible()
})

it('ignores a stale search response and retries options without reloading progress', async () => {
  const oldSearch = Promise.withResolvers<ReturnType<typeof pageResult>>()
  let failBeta = true
  vi.mocked(getProgressProjects).mockImplementation(async (search, page) => {
    if (search === 'Old') return oldSearch.promise
    if (search === 'Beta' && failBeta) throw new Error('Offline')
    return pageResult(page, search === 'Beta' ? [beta] : [alpha, beta])
  })
  render(<ProjectProgressSection />)
  await screen.findByRole('table')
  const input = screen.getByRole('combobox', { name: 'Project' })
  fireEvent.focus(input)
  fireEvent.change(input, { target: { value: 'Old' } })
  await waitFor(() => expect(getProgressProjects).toHaveBeenCalledWith('Old', 1))
  fireEvent.change(input, { target: { value: 'Beta' } })
  await screen.findByText('Unable to load project options. Please try again.')
  expect(screen.getByRole('option', { name: 'Alpha' })).toHaveAttribute('aria-disabled', 'true')
  const retry = screen.getByRole('button', { name: 'Try again' })
  failBeta = false
  retry.focus()
  fireEvent.click(retry)
  expect(screen.getByRole('heading', { name: 'Project options' })).toHaveFocus()
  expect(screen.getByRole('listbox', { name: 'Active projects' })).toBeVisible()
  await waitFor(() => expect(screen.queryByRole('option', { name: 'Alpha' })).not.toBeInTheDocument())
  await act(async () => oldSearch.resolve(pageResult(1, [alpha])))
  expect(screen.getByRole('option', { name: 'Beta' })).toBeVisible()
  expect(screen.queryByRole('option', { name: 'Alpha' })).not.toBeInTheDocument()
  expect(getProjectOutcomes).toHaveBeenCalledTimes(1)
})
