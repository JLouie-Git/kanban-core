import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useLocation } from 'react-router-dom'
import { MyProjectsSection } from '@app/routes/pages/MyProjectsSection'
import { type DashboardProject } from '@app/routes/pages/userDashboardApi'
import { TestRouter } from './TestRouter'

const auth = vi.hoisted(() => ({ status: 'authenticated', session: { token: 'test-token' } as { token: string } | null }))
vi.mock('@app/auth/useAuth', () => ({ useAuth: () => auth }))

function jsonResponse(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}

function project(overrides: Partial<DashboardProject> = {}): DashboardProject {
  return {
    projectId: 'project-1', name: 'Launch Roadmap',
    isActive: true, owner: { userId: 'owner-1', displayName: 'Ada Owner', userName: 'ada', email: 'ada@example.com' },
    activeBoardCount: 0, activeMemberCount: 12, ...overrides,
  }
}

function PathProbe() {
  return <output aria-label="Current path">{useLocation().pathname}</output>
}

function renderSection() {
  return render(<TestRouter initialEntries={['/dashboard']}><PathProbe /><MyProjectsSection /></TestRouter>)
}

describe('My Projects dashboard preview', () => {
  beforeEach(() => {
    auth.status = 'authenticated'
    auth.session = { token: 'test-token' }
  })
  afterEach(() => vi.unstubAllGlobals())

  it('uses only the preview API and displays at most five project rows in server order', async () => {
    const projects = Array.from({ length: 6 }, (_, index) => project({
      projectId: `project-${5 - index}`, name: `Project ${5 - index}`,
    }))
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(projects))
    vi.stubGlobal('fetch', fetcher)
    renderSection()

    const list = await screen.findByRole('table', { name: 'Recently updated projects' })
    const cards = within(list).getAllByRole('row').slice(1)
    expect(cards).toHaveLength(5)
    expect(cards.map(card => card.getAttribute('aria-label'))).toEqual(projects.slice(0, 5).map(item => `Open project ${item.name}, Active`))
    expect(within(list).queryByRole('link')).not.toBeInTheDocument()
    expect(screen.queryByText('Project 0')).not.toBeInTheDocument()
    expect(within(list).getAllByRole('columnheader').map(cell => cell.textContent)).toEqual([
      'Project', 'Owner', 'Status', 'Active boards', 'Active members',
    ])
    const row = within(list).getAllByRole('row')[1]
    expect(within(row).getByText('Ada Owner')).toBeVisible()
    expect(within(row).getByText('Active')).toBeVisible()
    expect(within(row).getAllByRole('cell').map(cell => cell.textContent).slice(3)).toEqual(['0', '12'])
    expect(fetcher).toHaveBeenCalledTimes(1)
    expect(fetcher).toHaveBeenCalledWith('https://localhost:7195/api/me/dashboard/projects', expect.objectContaining({ method: 'GET' }))
  })

  it('omits missing counts and suppresses all inactive project counts', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(jsonResponse([
      project({ activeBoardCount: undefined, activeMemberCount: null }),
      project({ projectId: 'inactive', name: 'Archived Migration', isActive: false }),
    ])))
    renderSection()
    const list = await screen.findByRole('table', { name: 'Recently updated projects' })
    for (const row of within(list).getAllByRole('row').slice(1)) {
      expect(within(row).getAllByRole('cell').map(cell => cell.textContent).slice(3)).toEqual(['—', '—'])
    }
    expect(within(list).getByText('Archived Migration')).toBeVisible()
    expect(within(list).getByText('Inactive')).toBeVisible()
    expect(within(list).getAllByText('Ada Owner')).toHaveLength(2)
  })

  it.each([true, false])('supports focus and router navigation for an isActive=%s project row', async isActive => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(jsonResponse([project({ isActive })])))
    renderSection()
    const card = await screen.findByRole('row', { name: `Open project Launch Roadmap, ${isActive ? 'Active' : 'Inactive'}` })
    card.focus()
    expect(card).toHaveFocus()
    expect(card.tabIndex).toBe(0)
    fireEvent.click(card)
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects\/project-1$/)
  })

  it.each(['Enter', ' '])('opens the project from a focused row with %s', async key => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(jsonResponse([project()])))
    renderSection()
    const row = await screen.findByRole('row', { name: 'Open project Launch Roadmap, Active' })
    row.focus()
    expect(row).toHaveFocus()
    fireEvent.keyDown(row, { key })
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects\/project-1$/)
  })

  it('keeps View all available during loading and navigates with the router', async () => {
    const response = Promise.withResolvers<Response>()
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockReturnValue(response.promise))
    renderSection()
    const link = screen.getByRole('link', { name: 'View all' })
    expect(within(screen.getByRole('region', { name: 'My Projects' })).getByRole('status')).toHaveTextContent('Loading your projects')
    expect(screen.queryByText('No projects yet')).not.toBeInTheDocument()
    link.focus()
    expect(link).toHaveFocus()
    expect(link).toHaveAttribute('href', '/projects')
    fireEvent.click(link)
    expect(screen.getByLabelText('Current path')).toHaveTextContent(/^\/projects$/)
    await act(async () => response.resolve(jsonResponse([])))
  })

  it('reuses the creation modal from the empty state and restores focus on cancel', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(jsonResponse([])))
    renderSection()
    expect(await screen.findByText('No projects yet')).toBeVisible()
    const create = screen.getByRole('button', { name: 'Create Project' })
    create.focus()
    expect(create).toHaveFocus()
    fireEvent.click(create)
    const modal = screen.getByRole('dialog', { name: 'Create project' })
    expect(within(modal).getByLabelText('Project name')).toBeVisible()
    const name = within(modal).getByLabelText('Project name')
    const cancel = within(modal).getByRole('button', { name: 'Cancel' })
    expect(name).toHaveFocus()
    fireEvent.keyDown(name, { key: 'Tab', shiftKey: true })
    expect(cancel).toHaveFocus()
    fireEvent.keyDown(cancel, { key: 'Tab' })
    expect(name).toHaveFocus()
    fireEvent.click(cancel)
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(create).toHaveFocus()
  })

  it('does not fetch projects or offer creation without authentication', async () => {
    const fetcher = vi.fn<typeof fetch>()
    vi.stubGlobal('fetch', fetcher)
    auth.status = 'unauthenticated'
    auth.session = null
    renderSection()
    expect(screen.queryByRole('button', { name: 'Create Project' })).not.toBeInTheDocument()
    await act(async () => {})
    expect(fetcher).not.toHaveBeenCalled()
  })

  it('keeps the error, placeholders, controls and focus stable through delayed retries', async () => {
    const failedRetry = Promise.withResolvers<Response>()
    const successfulRetry = Promise.withResolvers<Response>()
    const fetcher = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(jsonResponse({ message: 'Internal details' }, 500))
      .mockReturnValueOnce(failedRetry.promise)
      .mockReturnValueOnce(successfulRetry.promise)
    vi.stubGlobal('fetch', fetcher)
    renderSection()
    const retry = await screen.findByRole('button', { name: 'Try again' })
    const error = screen.getByRole('alert')
    const link = screen.getByRole('link', { name: 'View all' })
    const placeholders = document.querySelector('.my-projects-table')
    expect(error).not.toHaveTextContent('Internal details')
    retry.focus()
    fireEvent.click(retry)
    expect(screen.getByRole('heading', { name: 'My Projects' })).toHaveFocus()
    expect(screen.getByRole('alert')).toBe(error)
    expect(within(screen.getByRole('region', { name: 'My Projects' })).getByRole('status')).toHaveTextContent('Retrying')
    expect(document.querySelector('.my-projects-table')).toBe(placeholders)
    expect(screen.getByRole('link', { name: 'View all' })).toBe(link)
    await act(async () => failedRetry.resolve(jsonResponse({}, 500)))
    expect(screen.getByRole('button', { name: 'Try again' })).toBe(retry)
    expect(retry).toHaveFocus()
    fireEvent.click(retry)
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3))
    await act(async () => successfulRetry.resolve(jsonResponse([project()])))
    expect(screen.getByRole('heading', { name: 'My Projects' })).toHaveFocus()
    expect(screen.getByRole('row', { name: /Open project Launch Roadmap/ })).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows a safe permission message for forbidden responses without offering creation', async () => {
    vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(jsonResponse({}, 403)))
    renderSection()
    expect(await screen.findByText('You do not have permission to view your projects.')).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Create Project' })).not.toBeInTheDocument()
  })
})
