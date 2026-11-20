import { StrictMode } from 'react'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { UserDashboardPage } from '@app/routes/pages/UserDashboardPage'
import { clearAuthSession, saveAuthSession } from '@app/auth/authStorage'
import { subscribeToUnauthorized } from '@app/auth/authUnauthorized'
import { TestRouter } from './TestRouter'
import '@app/app/App.css'

vi.mock('@app/auth/useAuth', () => ({ useAuth: () => ({ status: 'authenticated', session: { token: 'test' } }) }))

const statisticsPath = '/api/me/dashboard/statistics'
const projectsPath = '/api/me/dashboard/projects'
const tasksPath = '/api/me/dashboard/tasks'
const progressPath = '/api/me/dashboard/projects/alpha/outcomes'
const timelinePath = '/api/me/dashboard/tasks/completion-history'
const sections = [
  ['Personal Statistics', statisticsPath],
  ['My Projects', projectsPath],
  ['My Assigned Tasks', tasksPath],
  ['Project Progress', progressPath],
  ['Task Completion Timeline', timelinePath],
] as const

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}

function success(url: URL) {
  switch (url.pathname) {
    case statisticsPath:
      return json({ totalProjects: 0, ownedProjects: 0, assignedTasks: 0, completedTasks: 0 })
    case projectsPath:
    case tasksPath:
      return json([])
    case '/api/projects':
      return json({ items: [{ id: 'alpha', isActive: true }], page: 1, totalPages: 1, totalCount: 1 })
    case '/api/projects/alpha':
      return json({ id: 'alpha', name: 'Alpha', isActive: true, isActiveMember: true })
    case '/api/me/dashboard/projects/lookup':
      return json({ items: [{ projectId: 'alpha', name: 'Alpha' }], page: 1, totalPages: 1, totalCount: 1 })
    case progressPath:
      return json({ totalTasks: 0, unfinished: 0, completed: 0, cancelled: 0, rejected: 0 })
    case timelinePath:
      return json({ range: url.searchParams.get('range'), periods: [{ periodStart: '2026-01-01', count: 0 }] })
    default:
      throw new Error(`Unexpected request: ${url}`)
  }
}

function setup(intercept: (url: URL) => Promise<Response> | Response | undefined = () => undefined) {
  const fetcher = vi.fn<typeof fetch>(async input => {
    const url = new URL(String(input))
    return intercept(url) ?? success(url)
  })
  vi.stubGlobal('fetch', fetcher)
  render(<StrictMode><TestRouter><UserDashboardPage /></TestRouter></StrictMode>)
  return fetcher
}

afterEach(() => {
  clearAuthSession()
  vi.unstubAllGlobals()
})

it('shows independent skeletons and allows successful sections to work while the others are pending', async () => {
  const pending = new Map(sections.map(([, path]) => [path, Promise.withResolvers<Response>()]))
  const fetcher = setup(url => pending.get(url.pathname as typeof sections[number][1])?.promise)
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(8))
  const stats = screen.getByRole('region', { name: 'Personal Statistics' })
  const projects = screen.getByRole('region', { name: 'My Projects' })
  const tasks = screen.getByRole('region', { name: 'My Assigned Tasks' })
  const progress = screen.getByRole('region', { name: 'Project Progress' })
  const timeline = screen.getByRole('region', { name: 'Task Completion Timeline' })
  const indicators = sections.map(([name]) => {
    const section = screen.getByRole('region', { name })
    const heading = within(section).getByRole('heading', { name })
    const indicator = heading.parentElement!.querySelector('.loading-indicator')!
    expect(indicator).toBeVisible()
    expect(indicator).toHaveAttribute('aria-hidden', 'false')
    expect(indicator.querySelector('.state-spinner')).toBeVisible()
    return indicator
  })
  expect(timeline.querySelector('.admin-history-caption .loading-indicator')).not.toBeInTheDocument()
  expect(stats.querySelectorAll('.dashboard-statistics-placeholder')).toHaveLength(4)
  expect(projects.querySelector('.assigned-tasks-placeholder')).toBeVisible()
  expect(tasks.querySelector('.assigned-tasks-placeholder')).toBeVisible()
  expect(progress.querySelector('.project-progress-skeleton')).toBeVisible()
  expect(timeline.querySelector('.admin-history-skeleton')).toBeVisible()

  await act(async () => pending.get(statisticsPath)!.resolve(success(new URL(`https://localhost${statisticsPath}`))))
  expect(within(stats).getByRole('link', { name: 'Total Projects 0' })).toBeVisible()
  expect(within(stats).getByRole('button', { name: /Completed Tasks 0/ })).toBeEnabled()
  expect(tasks.querySelector('.assigned-tasks-placeholder')).toBeVisible()
  await act(async () => {
    for (const [, path] of sections.slice(1)) pending.get(path)!.resolve(success(new URL(`https://localhost${path}?range=CurrentYear`)))
  })
  expect(screen.getByText('No projects yet')).toBeVisible()
  expect(screen.getByText('No assigned tasks match this filter.')).toBeVisible()
  expect(screen.getByRole('table', { name: 'Task outcomes for Alpha' })).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  // Strict Mode and section completion must not issue duplicate requests.
  expect(fetcher).toHaveBeenCalledTimes(8)
  sections.forEach(([name], index) => {
    const heading = within(screen.getByRole('region', { name })).getByRole('heading', { name })
    expect(heading.parentElement!.querySelector('.loading-indicator')).toBe(indicators[index])
    expect(indicators[index]).toHaveAttribute('aria-hidden', 'true')
    expect(indicators[index]).not.toBeVisible()
  })
})

it.each(sections)('retries only %s while preserving other controls and selections', async (name, failedPath) => {
  const retry = Promise.withResolvers<Response>()
  let attempts = 0
  const fetcher = setup(url => {
    if (url.pathname === failedPath) {
      attempts += 1
      return attempts === 1 ? json({ message: 'Private server details' }, 500) : retry.promise
    }
  })
  const section = screen.getByRole('region', { name })
  const alert = await within(section).findByRole('alert')
  const heading = within(section).getByRole('heading', { name })
  const indicator = heading.parentElement!.querySelector('.loading-indicator')!
  expect(indicator).not.toBeVisible()
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(8))
  expect(alert).not.toHaveTextContent('Private server details')
  const filter = screen.getByRole('combobox', { name: 'Task outcome' })
  const expectedOutcome = failedPath === tasksPath ? 'unfinished' : 'completed'
  if (failedPath !== tasksPath) {
    fireEvent.change(filter, { target: { value: expectedOutcome } })
    await screen.findByText('No assigned tasks match this filter.')
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(9))
  }
  const range = screen.getByRole('combobox', { name: 'Date range' })
  const expectedRange = failedPath === timelinePath ? 'CurrentYear' : 'Last30Days'
  if (failedPath !== timelinePath) {
    fireEvent.change(range, { target: { value: expectedRange } })
    await waitFor(() => expect(screen.getByText('Showing Last 30 Days (UTC)')).toBeVisible())
  }
  const selection = screen.getByRole('combobox', { name: 'Project' })
  expect(selection).toHaveValue('Alpha')
  expect(range).toHaveValue(expectedRange)
  const beforeRetry = fetcher.mock.calls.length
  const button = within(section).getByRole('button', { name: 'Try again' })
  button.focus()
  fireEvent.click(button)
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(beforeRetry + 1))
  expect(new URL(String(fetcher.mock.lastCall![0])).pathname).toBe(failedPath)
  expect(filter).toHaveValue(expectedOutcome)
  expect(selection).toHaveValue('Alpha')
  expect(range).toHaveValue(expectedRange)
  expect(alert).toBeInTheDocument()
  expect(indicator).toBeVisible()
  expect(indicator).toHaveAttribute('aria-hidden', 'false')
  expect(within(section).getByRole('status')).toHaveTextContent('Retrying')
  await act(async () => retry.resolve(success(new URL(`https://localhost${failedPath}?range=CurrentYear`))))
  await waitFor(() => expect(within(section).queryByRole('alert')).not.toBeInTheDocument())
  expect(indicator).not.toBeVisible()
  expect(fetcher).toHaveBeenCalledTimes(beforeRetry + 1)
  expect(filter).toHaveValue(expectedOutcome)
  expect(selection).toHaveValue('Alpha')
})

it.each(sections)('handles access denial in %s without displaying server details', async (name, deniedPath) => {
  setup(url => url.pathname === deniedPath ? json({ message: 'Private server details' }, 403) : undefined)
  const section = screen.getByRole('region', { name })
  if (deniedPath === progressPath) {
    await within(section).findByText(/no longer accessible or active/)
    expect(screen.getByRole('combobox', { name: 'Project' })).toHaveValue('')
  } else {
    expect(await within(section).findByRole('alert')).toHaveTextContent(/permission/)
    await waitFor(() => expect(screen.getByRole('combobox', { name: 'Project' })).toHaveValue('Alpha'))
  }
  expect(screen.queryByText('Private server details')).not.toBeInTheDocument()
  expect(screen.getByRole('combobox', { name: 'Task outcome' })).toHaveValue('unfinished')
})

it('uses the shared unauthorized handler for expired authentication', async () => {
  saveAuthSession({ token: 'test', expiresAt: '2099-01-01T00:00:00Z', user: null })
  const unauthorized = vi.fn()
  const unsubscribe = subscribeToUnauthorized(unauthorized)
  try {
    setup(url => url.pathname === statisticsPath ? json({ message: 'Private server details' }, 401) : undefined)
    await screen.findByRole('alert')
    expect(unauthorized).toHaveBeenCalledExactlyOnceWith('test')
    expect(screen.queryByText('Private server details')).not.toBeInTheDocument()
  } finally {
    unsubscribe()
  }
})
