import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { useLocation, useNavigate } from 'react-router-dom'
import { ProjectsPage } from '@app/routes/pages/ProjectsPage'
import { getMyProjects } from '@app/projects/projectsApi'
import { TestRouter } from './TestRouter'

const auth = vi.hoisted(() => ({ session: { token: 'test' } }))
vi.mock('@app/auth/useAuth', () => ({ useAuth: () => auth }))
afterEach(() => vi.unstubAllGlobals())

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json' } })
}
function page(name = 'Launch', pageNumber = 1, totalCount = 21) {
  return { items: [{ id: name, name, description: '', isActive: true }], page: pageNumber, pageSize: 20, totalCount, totalPages: Math.ceil(totalCount / 20) }
}
function Probe() {
  const location = useLocation()
  const navigate = useNavigate()
  return <><output aria-label="Current path">{location.pathname + location.search}</output><button onClick={() => navigate(-1)}>Go back</button></>
}
function renderProjects(path = '/projects') {
  return render(<TestRouter initialEntries={[path]}><Probe /><ProjectsPage /></TestRouter>)
}

it('sends combined filters to the API and keeps the existing default request unchanged', async () => {
  const fetcher = vi.fn().mockImplementation(async () => json(page()))
  vi.stubGlobal('fetch', fetcher)
  await getMyProjects()
  await getMyProjects(2, 10, true, 'inactive', ' release & launch ')
  const urls = fetcher.mock.calls.map(([url]) => new URL(String(url)))
  expect(urls[0].search).toBe('?page=1&pageSize=20')
  expect(Object.fromEntries(urls[1].searchParams)).toEqual({ page: '2', pageSize: '10', ownedByMe: 'true', isActive: 'false', search: 'release & launch' })
})

it('shows separate status and ownership controls in the search toolbar and combines their URL state', async () => {
  const fetcher = vi.fn().mockImplementation(async () => json(page()))
  vi.stubGlobal('fetch', fetcher)
  renderProjects('/projects?ownership=owned&status=inactive&search=release')
  await screen.findByRole('button', { name: /Launch/i })
  const status = screen.getByRole('combobox', { name: 'Status' })
  const ownership = screen.getByRole('combobox', { name: 'Project ownership' })
  expect(status).toHaveValue('inactive')
  expect(ownership).toHaveValue('owned')
  expect(screen.getByRole('searchbox', { name: 'Search projects' })).toHaveValue('release')
  status.focus()
  fireEvent.change(status, { target: { value: 'active' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  expect(status).toHaveFocus()
  let url = new URL(String(fetcher.mock.calls[1][0]))
  expect(Object.fromEntries(url.searchParams)).toEqual({ page: '1', pageSize: '20', ownedByMe: 'true', isActive: 'true', search: 'release' })
  fireEvent.change(ownership, { target: { value: 'all' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3))
  url = new URL(String(fetcher.mock.calls[2][0]))
  expect(url.searchParams.has('ownedByMe')).toBe(false)
  expect(url.searchParams.get('isActive')).toBe('true')
  expect(url.searchParams.get('search')).toBe('release')
  fireEvent.click(screen.getByRole('button', { name: 'Go back' }))
  await waitFor(() => expect(ownership).toHaveValue('owned'))
  expect(status).toHaveValue('active')
})

it('debounces search and resets pagination while preserving the other filters and input focus', async () => {
  const fetcher = vi.fn().mockImplementation(async input => {
    const url = new URL(String(input))
    return json(page(url.searchParams.get('search') || 'Launch', Number(url.searchParams.get('page'))))
  })
  vi.stubGlobal('fetch', fetcher)
  renderProjects('/projects?ownership=owned&status=active')
  await screen.findByRole('button', { name: /Launch/i })
  fireEvent.click(screen.getByRole('button', { name: 'Next' }))
  await screen.findByText('Page 2 of 2 - 21 projects')
  const search = screen.getByRole('searchbox', { name: 'Search projects' })
  search.focus()
  fireEvent.change(search, { target: { value: 'Re' } })
  fireEvent.change(search, { target: { value: 'Release' } })
  await screen.findByRole('button', { name: /Release/i })
  expect(search).toHaveFocus()
  const urls = fetcher.mock.calls.map(([input]) => new URL(String(input)))
  expect(urls).toHaveLength(3)
  expect(Object.fromEntries(urls[2].searchParams)).toEqual({ page: '1', pageSize: '20', ownedByMe: 'true', isActive: 'true', search: 'Release' })
  expect(screen.getByLabelText('Current path')).toHaveTextContent('search=Release')
})

it('keeps the controls stable through delayed filtering, failure, and a retry of the same combination', async () => {
  const pending = Promise.withResolvers<Response>()
  const retry = Promise.withResolvers<Response>()
  const fetcher = vi.fn().mockResolvedValueOnce(json(page())).mockReturnValueOnce(pending.promise).mockReturnValueOnce(retry.promise)
  vi.stubGlobal('fetch', fetcher)
  renderProjects('/projects?ownership=owned')
  const card = await screen.findByRole('button', { name: /Launch/i })
  const status = screen.getByRole('combobox', { name: 'Status' })
  const search = screen.getByRole('searchbox')
  status.focus()
  fireEvent.change(status, { target: { value: 'inactive' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  expect(status).toHaveFocus()
  expect(card.closest('[data-placeholder]')).toHaveAttribute('inert')
  const loading = screen.getByRole('status', { name: 'Loading owned projects…' })
  expect(loading.closest('.projects-header')).not.toBeNull()
  expect(loading.closest('.projects-filter-toolbar')).toBeNull()
  expect(screen.getByText('Loading owned projects…')).toHaveClass('sr-only')
  await act(() => pending.resolve(json({}, 500)))
  await screen.findByRole('alert')
  const retryButton = screen.getByRole('button', { name: 'Try again' })
  retryButton.focus()
  fireEvent.click(retryButton)
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3))
  expect(fetcher.mock.calls[2][0]).toBe(fetcher.mock.calls[1][0])
  expect(screen.getByRole('combobox', { name: 'Status' })).toBe(status)
  expect(screen.getByRole('searchbox')).toBe(search)
  await act(() => retry.resolve(json(page('Archived'))))
  expect(await screen.findByRole('button', { name: /Archived/i })).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(loading).toHaveAttribute('aria-hidden', 'true')
})

it('ignores a superseded status response and clears filters without changing ownership', async () => {
  const stale = Promise.withResolvers<Response>()
  const fetcher = vi.fn().mockResolvedValueOnce(json(page())).mockReturnValueOnce(stale.promise).mockResolvedValue(json(page('Current')))
  vi.stubGlobal('fetch', fetcher)
  renderProjects('/projects?ownership=owned')
  await screen.findByRole('button', { name: /Launch/i })
  const status = screen.getByRole('combobox', { name: 'Status' })
  fireEvent.change(status, { target: { value: 'active' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  fireEvent.change(status, { target: { value: 'inactive' } })
  await screen.findByRole('button', { name: /Current/i })
  await act(() => stale.resolve(json(page('Stale'))))
  expect(screen.queryByRole('button', { name: /Stale/i })).not.toBeInTheDocument()
  fireEvent.change(status, { target: { value: 'all' } })
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(4))
  expect(new URL(String(fetcher.mock.calls[3][0])).search).toBe('?page=1&pageSize=20&ownedByMe=true')
})

it('shows a filtered empty state instead of suggesting the workspace has no projects', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 })))
  renderProjects('/projects?status=inactive')
  expect(await screen.findByText('No matching projects')).toBeVisible()
  expect(screen.queryByText('No projects yet')).not.toBeInTheDocument()
})
