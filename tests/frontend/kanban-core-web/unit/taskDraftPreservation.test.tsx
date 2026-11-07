import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { BoardPage } from '@app/routes/pages/BoardPage'
import type { BoardInvalidation } from '@app/realtime/boardRealtime'
import type { BoardTaskDetails } from '@app/boards/boardApi'
import { getTaskComments, updateTaskComment, type TaskComment } from '@app/boards/taskCommentsApi'
import { saveAuthSession, clearAuthSession } from '@app/auth/authStorage'
import { ApiError } from '@app/lib/api'
import { requestSignOut } from '@app/auth/authSessionEvents'

const realtime = vi.hoisted(() => ({ listener: (_event: BoardInvalidation) => {} }))
// Keep board workflow tests independent of the separately tested comments reader.
vi.mock('@app/boards/taskCommentsApi', () => ({
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
  createTaskComment: vi.fn(),
  getTaskComments: vi.fn(),
  getTaskCommentRevisions: async () => [],
  getTaskComment: vi.fn(),
  updateTaskComment: vi.fn(),
  deleteTaskComment: vi.fn(),
}))

vi.mock('@app/realtime/useBoardRealtime', () => ({
  useBoardRealtime: (_boardId: string, listener: (event: BoardInvalidation) => void) => { realtime.listener = listener },
}))
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks(); clearAuthSession() })

async function setup(editTask = true, comments: TaskComment[] = []) {
  vi.mocked(getTaskComments).mockResolvedValue({ items: comments, nextCursor: null })
  const state = {
    task: {
      id: 'task-a', boardId: 'board-a', columnId: 'column-a', statusId: 'status-a',
      title: 'Original task', description: null, order: 1, version: 2,
      dueDate: '2099-01-01T00:00:00Z', isActive: true, assigneeUserId: null,
      assigneeDisplayName: null, assigneeUserName: null, outcome: 'None', finishedAt: null,
      createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:00:00Z',
    } as BoardTaskDetails,
    putError: 0,
    postError: 0,
    getError: 0,
    pendingRead: null as Promise<Response> | null,
    pendingSave: null as Promise<Response> | null,
  }
  const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
    status, headers: { 'content-type': 'application/json' },
  })
  const fetcher = vi.fn<typeof fetch>(async (input, init) => {
    const url = String(input)
    if (url.endsWith('/workspace-summary')) return json({
      id: 'board-a', projectId: 'project-a', name: 'Board', isActive: true,
      isOwner: true, isActiveMember: true, isProjectActive: true, status: 'Ongoing',
    })
    if (url.endsWith('/columns')) return json([{ id: 'column-a', boardId: 'board-a', name: 'Column', order: 1, version: 2, isActive: true }])
    if (url.endsWith('/statuses')) return json([{ id: 'status-a', boardId: 'board-a', name: 'Open', outcome: state.task.outcome, version: 2, isActive: true }])
    if (url.includes('/tasks?')) return json([state.task])
    if (url.endsWith('/tasks') && init?.method === 'POST') {
      return state.postError ? json({ error: 'Status is inactive.' }, state.postError) : json(state.task)
    }
    if (url.endsWith('/tasks/task-a')) {
      if (init?.method === 'PUT') {
        if (state.pendingSave) return state.pendingSave
        if (state.putError) return json({ error: state.putError === 409 ? 'Task was modified by another user.' : 'Save failed.' }, state.putError)
        state.task = { ...state.task, ...JSON.parse(String(init.body)), version: state.task.version + 1 }
        return new Response(null, { status: 204 })
      }
      if (state.pendingRead) return state.pendingRead
      if (state.getError) return json({ error: state.getError === 404 ? 'Task not found.' : 'Refresh failed.' }, state.getError)
      return json(state.task)
    }
    return json({ items: [] })
  })
  vi.stubGlobal('fetch', fetcher)
  const router = createMemoryRouter([
    { path: '/projects/:projectId/boards/:boardId', element: <><Link to="/destination">Other page</Link><BoardPage /></> },
    { path: '*', element: <p>Another page</p> },
  ], { initialEntries: ['/previous', '/projects/project-a/boards/board-a'] })
  render(<RouterProvider router={router} />)
  fireEvent.click(await screen.findByRole('button', { name: /Open Original task details/ }))
  await screen.findByRole('region', { name: 'Task information' })
  if (editTask) {
    fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
    fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'My draft' } })
  }
  async function notify() {
    const columnReads = fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns')).length
    await act(async () => realtime.listener({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason: 'updated',
    } }))
    await waitFor(() => expect(fetcher.mock.calls.filter(([url]) => String(url).endsWith('/columns')).length).toBeGreaterThan(columnReads))
  }
  async function review() {
    const button = await screen.findByRole('button', { name: 'Review updates', exact: true })
    await waitFor(() => expect(button).toBeEnabled())
    await act(async () => { fireEvent.click(button) })
    return await screen.findByRole('dialog', { name: 'Review task updates' })
  }
  const save = () => fireEvent.click(screen.getByRole('button', { name: 'Confirm task changes' }))
  return { state, fetcher, json, notify, review, save, router }
}

async function setupCommentConflict() {
  saveAuthSession({ token: `header.${btoa(JSON.stringify({ sub: 'author' }))}.signature`, expiresAt: '2099-01-01T00:00:00Z', user: null })
  const context = await setup(false, [{
    id: 'comment', version: 1, authorUserId: 'author', content: 'Original comment',
    createdAt: '2026-10-21T01:00:00Z', updatedAt: '2026-10-21T01:00:00Z', isEdited: false, replyCount: 0,
  }])
  vi.mocked(updateTaskComment).mockRejectedValue(new ApiError({ status: 409, statusText: 'Conflict', message: 'Comment was modified by another session. Reload before trying again.' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
  fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Conflicting comment draft' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
  await screen.findByText(/This comment changed in another session/)
  return context
}

it.each([false, true])('Escape returns from the task drawer and protects unsaved edits (dirty: %s)', async dirty => {
  await setup()
  await act(async () => {})
  if (!dirty) fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Original task' } })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  if (dirty) {
    fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Unsaved title' } })
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(confirm).toHaveBeenCalledWith('Discard unsaved task changes?')
    expect(screen.getByLabelText('Task title')).toHaveValue('Unsaved title')
    confirm.mockReturnValue(true)
  }
  fireEvent.keyDown(document, { key: 'Escape' })
  expect(screen.queryByRole('dialog', { name: 'Edit task' })).not.toBeInTheDocument()
  expect(screen.queryByRole('dialog', { name: 'Original task' })).not.toBeInTheDocument()
  if (!dirty) expect(confirm).not.toHaveBeenCalled()
})

it.each(['Escape', 'close button', 'backdrop'])('preserves a conflicting comment draft during %s dismissal', async dismissal => {
  await setupCommentConflict()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)

  if (dismissal === 'Escape') {
    fireEvent.keyDown(screen.getByLabelText('Comment content'), { key: 'Escape' })
    expect(confirm).not.toHaveBeenCalled()
  } else if (dismissal === 'close button') {
    fireEvent.click(screen.getByRole('button', { name: 'Close task details' }))
    expect(confirm).toHaveBeenCalledWith('Discard unsaved comment changes?')
  } else {
    fireEvent.mouseDown(screen.getByRole('dialog', { name: 'Original task' }).parentElement!)
    expect(confirm).not.toHaveBeenCalled()
  }
  expect(screen.getByLabelText('Comment content')).toHaveValue('Conflicting comment draft')
  expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
  expect(screen.getByRole('dialog', { name: 'Original task' })).toBeInTheDocument()

  confirm.mockReturnValue(true)
  fireEvent.click(screen.getByRole('button', { name: 'Close task details' }))
  expect(screen.queryByRole('dialog', { name: 'Original task' })).not.toBeInTheDocument()
  expect(screen.queryByLabelText('Comment content')).not.toBeInTheDocument()
})

it.each(['link', 'back'] as const)('guards a conflicting comment draft during %s navigation', async navigation => {
  const context = await setupCommentConflict()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  async function navigate() {
    await act(async () => {
      if (navigation === 'link') fireEvent.click(screen.getByRole('link', { name: 'Other page' }))
      else await context.router.navigate(-1)
    })
  }
  await navigate()
  expect(confirm).toHaveBeenCalledExactlyOnceWith('Discard unsaved comment changes?')
  expect(context.router.state.location.pathname).toBe('/projects/project-a/boards/board-a')
  expect(screen.getByLabelText('Comment content')).toHaveValue('Conflicting comment draft')

  confirm.mockReturnValue(true)
  await navigate()
  await screen.findByText('Another page')
  expect(context.router.state.location.pathname).toBe(navigation === 'link' ? '/destination' : '/previous')
})

it('guards voluntary sign-out while a conflicting comment draft is open', async () => {
  await setupCommentConflict()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  expect(requestSignOut()).toBe(false)
  expect(confirm).toHaveBeenCalledExactlyOnceWith('Discard unsaved comment changes?')
  expect(screen.getByLabelText('Comment content')).toHaveValue('Conflicting comment draft')
  confirm.mockReturnValue(true)
  expect(requestSignOut()).toBe(true)
})

it('requires separate confirmation for unsaved task and comment work', async () => {
  const context = await setup(false)
  fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'New comment draft' } })
  fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
  fireEvent.change(screen.getByLabelText('Task title'), { target: { value: 'Task draft' } })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(true).mockReturnValueOnce(false)
  await act(async () => { await context.router.navigate('/destination') })
  expect(confirm.mock.calls).toEqual([['Discard unsaved task changes?'], ['Discard unsaved comment changes?']])
  expect(context.router.state.location.pathname).toBe('/projects/project-a/boards/board-a')
  expect(screen.getByLabelText('Task title')).toHaveValue('Task draft')
  expect(screen.getByLabelText('Add a comment')).toHaveValue('New comment draft')
})

it.each(['link', 'back'] as const)('guards unsaved drafts during %s navigation', async navigation => {
  const context = await setup()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  async function navigate() {
    await act(async () => {
      if (navigation === 'link') fireEvent.click(screen.getByRole('link', { name: 'Other page' }))
      else await context.router.navigate(-1)
    })
  }
  await navigate()
  expect(confirm).toHaveBeenCalledTimes(1)
  expect(context.router.state.location.pathname).toBe('/projects/project-a/boards/board-a')
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  confirm.mockReturnValue(true)
  await navigate()
  await screen.findByText('Another page')
  expect(context.router.state.location.pathname).toBe(navigation === 'link' ? '/destination' : '/previous')
  expect(confirm).toHaveBeenCalledTimes(2)
})

it.each(['link', 'back'] as const)('guards a dirty drawer during %s navigation with Create task open', async navigation => {
  const context = await setup()
  const draftTitle = screen.getByLabelText('Task title')
  const warn = vi.spyOn(console, 'warn')
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Add task' })) })
  await screen.findByRole('dialog', { name: 'Create task' })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  async function navigate() {
    await act(async () => {
      if (navigation === 'link') fireEvent.click(screen.getByRole('link', { name: 'Other page' }))
      else await context.router.navigate(-1)
    })
  }
  await navigate()
  expect(confirm).toHaveBeenCalledTimes(1)
  expect(context.router.state.location.pathname).toBe('/projects/project-a/boards/board-a')
  expect(draftTitle).toBeInTheDocument()
  expect(draftTitle).toHaveValue('My draft')
  expect(screen.getByRole('dialog', { name: 'Create task' })).toBeInTheDocument()
  expect(warn).not.toHaveBeenCalledWith('A router only supports one blocker at a time')
  confirm.mockReturnValue(true)
  await navigate()
  await screen.findByText('Another page')
  expect(context.router.state.location.pathname).toBe(navigation === 'link' ? '/destination' : '/previous')
  expect(confirm).toHaveBeenCalledTimes(2)
})

it.each([false, true])('shows the fetched server values after cancelling a stale edit (review applied: %s)', async apply => {
  const context = await setup()
  context.state.task = { ...context.state.task, title: 'Server title', version: 3 }
  context.state.putError = 409
  context.save()
  await screen.findByText('This task changed while you were editing.')
  const modal = await context.review()
  if (apply) {
    fireEvent.click(within(modal).getByLabelText('Keep my title'))
    fireEvent.click(within(modal).getByRole('button', { name: 'Apply reviewed updates' }))
  } else {
    fireEvent.click(within(modal).getByRole('button', { name: 'Keep editing' }))
  }
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  const taskReads = context.fetcher.mock.calls.filter(([url, init]) => String(url).endsWith('/tasks/task-a') && !init?.method).length
  fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
  await screen.findByRole('heading', { name: 'Server title', level: 2 })
  fireEvent.click(screen.getByRole('button', { name: 'Edit task' }))
  expect(screen.getByLabelText('Task title')).toHaveValue('Server title')
  expect(context.fetcher.mock.calls.filter(([url, init]) => String(url).endsWith('/tasks/task-a') && !init?.method)).toHaveLength(taskReads)
})

it('preserves a realtime draft, confirms a non-conflicting merge, and saves the reviewed version', async () => {
  const context = await setup()
  context.state.task = { ...context.state.task, description: 'Server text', outcome: 'Completed', finishedAt: '2026-10-14T00:00:00Z', version: 3 }
  await context.notify()
  await screen.findByText('This task changed while you were editing.')
  await waitFor(() => expect(screen.getByRole('button', { name: 'Confirm task changes' })).toBeEnabled())
  const callsBeforeReview = context.fetcher.mock.calls.length
  context.save()
  const modal = await screen.findByRole('dialog', { name: 'Review task updates' })
  expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
  expect(context.fetcher.mock.calls.slice(callsBeforeReview).map(([url]) => String(url))).toEqual([expect.stringMatching(/\/tasks\/task-a$/)])
  expect(within(modal).getByText('Finished at (server controlled)')).toBeInTheDocument()
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  fireEvent.click(within(modal).getByRole('button', { name: 'Keep editing' }))
  expect(screen.getByLabelText('Description')).toHaveValue('')
  const reopened = await context.review()
  fireEvent.click(within(reopened).getByRole('button', { name: 'Apply reviewed updates' }))
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  expect(screen.getByLabelText('Description')).toHaveValue('Server text')
  expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
  context.save()
  await waitFor(() => expect(context.fetcher.mock.calls.find(([, init]) => init?.method === 'PUT')?.[1]?.body).toContain('"version":3'))
  await screen.findByRole('region', { name: 'Task information' })
  expect(screen.queryByText('This task changed while you were editing.')).not.toBeInTheDocument()
})

it('expands long review descriptions without changing the merged text', async () => {
  const context = await setup()
  const description = 'A detailed server description. '.repeat(20)
  context.state.task = { ...context.state.task, description, version: 3 }
  await context.notify()
  const modal = await context.review()
  expect(within(modal).queryByText(description.trim())).not.toBeInTheDocument()
  const expand = within(modal).getByRole('button', { name: 'See more' })
  expect(expand).toHaveAttribute('aria-expanded', 'false')
  fireEvent.click(expand)
  expect(within(modal).getByText(description.trim())).toBeInTheDocument()
  const collapse = within(modal).getByRole('button', { name: 'See less' })
  expect(collapse).toHaveAttribute('aria-expanded', 'true')
  fireEvent.click(collapse)
  expect(within(modal).queryByText(description.trim())).not.toBeInTheDocument()
  fireEvent.click(within(modal).getByRole('button', { name: 'Apply reviewed updates' }))
  expect(screen.getByLabelText('Description')).toHaveValue(description)
  context.save()
  await screen.findByRole('region', { name: 'Task information' })
  const drawerDescription = within(screen.getByRole('region', { name: 'Description', exact: true }))
  expect(drawerDescription.getByText(description.trim()).closest('.task-description-collapsed')).not.toBeNull()
  fireEvent.click(drawerDescription.getByRole('button', { name: 'See more' }))
  expect(drawerDescription.getByText(description.trim()).closest('.task-description-collapsed')).toBeNull()
  fireEvent.click(drawerDescription.getByRole('button', { name: 'See less' }))
  expect(drawerDescription.getByText(description.trim()).closest('.task-description-collapsed')).not.toBeNull()
})

it('preserves stale-save drafts and requires explicit conflict choices', async () => {
  const context = await setup()
  context.state.task = { ...context.state.task, title: 'Server title', version: 3 }
  context.state.putError = 409
  context.save()
  await screen.findByText('This task changed while you were editing.')
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  const modal = await context.review()
  const confirm = within(modal).getByRole('button', { name: 'Apply reviewed updates' })
  expect(confirm).toBeDisabled()
  fireEvent.click(within(modal).getByLabelText('Keep my title'))
  fireEvent.click(confirm)
  context.state.putError = 0
  context.save()
  await waitFor(() => expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(2))
  const request = context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')[1][1]
  expect(JSON.parse(String(request?.body))).toMatchObject({ title: 'My draft', version: 3 })
})

it('rejects an obsolete review and compares again from the confirmed baseline', async () => {
  const context = await setup()
  context.state.task = { ...context.state.task, description: 'First server text', version: 3 }
  await context.notify()
  let modal = await context.review()
  fireEvent.click(within(modal).getByRole('button', { name: 'Apply reviewed updates' }))
  fireEvent.change(screen.getByLabelText('Description'), { target: { value: 'My second text' } })
  context.state.task = { ...context.state.task, description: 'Second server text', version: 4 }
  await context.notify()
  modal = await context.review()
  expect(within(modal).getByText('First server text')).toBeInTheDocument()
  expect(within(modal).getByLabelText('Keep my description')).toBeInTheDocument()
  context.state.task = { ...context.state.task, description: 'Third server text', version: 5 }
  await context.notify()
  await within(modal).findByText('Another update arrived. Review updates again before confirming.')
  expect(within(modal).getByRole('button', { name: 'Apply reviewed updates' })).toBeDisabled()
  await act(async () => { fireEvent.click(within(modal).getByRole('button', { name: 'Review updates again' })) })
  modal = await screen.findByRole('dialog', { name: 'Review task updates' })
  expect(within(modal).getByText('Third server text')).toBeInTheDocument()
})

it.each([404, 500])('preserves the draft on a failed refresh (%s) and allows retry', async status => {
  const context = await setup()
  context.state.task = { ...context.state.task, description: 'Server text', version: 3 }
  await context.notify()
  await screen.findByText('This task changed while you were editing.')
  context.state.getError = status
  fireEvent.click(screen.getByRole('button', { name: 'Review updates' }))
  await screen.findByText(/Review updates to retry/)
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  context.state.getError = 0
  const modal = await context.review()
  fireEvent.click(within(modal).getByRole('button', { name: 'Apply reviewed updates' }))
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
})

it('preserves the draft on save failure and warns before cancel or close', async () => {
  const context = await setup()
  context.state.putError = 500
  context.save()
  await screen.findByText('Save failed.')
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
  fireEvent.click(screen.getByRole('button', { name: 'Close task details' }))
  expect(confirm).toHaveBeenCalledTimes(2)
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  confirm.mockReturnValue(true)
  fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
  await screen.findByRole('region', { name: 'Task information' })
})

it('discards a review response started before another realtime update', async () => {
  const context = await setup()
  context.state.task = { ...context.state.task, version: 3 }
  await context.notify()
  await screen.findByText('This task changed while you were editing.')
  let finish: (response: Response) => void = () => {}
  context.state.pendingRead = new Promise(resolve => { finish = resolve })
  fireEvent.click(screen.getByRole('button', { name: 'Review updates' }))
  await screen.findByRole('button', { name: 'Loading updates...' })
  context.state.task = { ...context.state.task, title: 'Newest task', version: 4 }
  await context.notify()
  await screen.findByRole('article', { name: 'Newest task' })
  await act(async () => finish(context.json({ ...context.state.task, title: 'Obsolete title', version: 3 })))
  expect(screen.queryByRole('dialog', { name: 'Review task updates' })).not.toBeInTheDocument()
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
})

it('keeps an inaccessible draft visible and blocks saving after subscription loss', async () => {
  const context = await setup()
  act(() => realtime.listener({ reason: 'subscription-unavailable', boardId: 'board-a' }))
  await screen.findByText(/Saving is unavailable/)
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  context.save()
  expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
})

it('does not report the current editor’s successful save as a concurrent update', async () => {
  const context = await setup()
  let finish: (response: Response) => void = () => {}
  context.state.pendingSave = new Promise(resolve => { finish = resolve })
  context.save()
  await waitFor(() => expect(context.fetcher.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(true))
  context.state.task = { ...context.state.task, title: 'My draft', version: 3 }
  await context.notify()
  await screen.findByRole('article', { name: 'My draft' })
  expect(screen.queryByText('This task changed while you were editing.')).not.toBeInTheDocument()
  await act(async () => finish(new Response(null, { status: 204 })))
  await screen.findByRole('region', { name: 'Task information' })
  expect(screen.queryByText('This task changed while you were editing.')).not.toBeInTheDocument()
})

it('shows deactivation as read-only, preserves the draft, and blocks saving', async () => {
  const context = await setup()
  context.state.task = { ...context.state.task, isActive: false, version: 3 }
  await context.notify()
  const modal = await context.review()
  expect(within(modal).getByText('Active state (server controlled)')).toBeInTheDocument()
  fireEvent.click(within(modal).getByRole('button', { name: 'Apply reviewed updates' }))
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  expect(screen.getByRole('button', { name: 'Confirm task changes' })).toBeDisabled()
  context.save()
  expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
})

it('warns on browser unload and dismisses a comparison without discarding the draft', async () => {
  const context = await setup()
  const unload = new Event('beforeunload', { cancelable: true })
  window.dispatchEvent(unload)
  expect(unload.defaultPrevented).toBe(true)
  context.state.task = { ...context.state.task, description: 'Server text', version: 3 }
  await context.notify()
  const modal = await context.review()
  expect(modal).toHaveFocus()
  fireEvent.keyDown(modal, { key: 'Escape' })
  expect(screen.queryByRole('dialog', { name: 'Review task updates' })).not.toBeInTheDocument()
  expect(screen.getByLabelText('Task title')).toHaveValue('My draft')
  await waitFor(() => expect(screen.getByRole('button', { name: 'Confirm task changes' })).toBeEnabled())
  context.save()
  await screen.findByRole('dialog', { name: 'Review task updates' })
  expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
})

it('keeps Task creation on its existing reload-and-retry path', async () => {
  const context = await setup()
  vi.spyOn(window, 'confirm').mockReturnValueOnce(true)
  fireEvent.click(screen.getByRole('button', { name: 'Cancel task changes' }))
  fireEvent.click(screen.getByRole('button', { name: 'Close task details' }))
  fireEvent.click(screen.getByRole('button', { name: 'Add task' }))
  const modal = await screen.findByRole('dialog', { name: 'Create task' })
  fireEvent.change(within(modal).getByLabelText('Task title'), { target: { value: 'New task' } })
  fireEvent.change(within(modal).getByLabelText('Due date'), { target: { value: '2099-01-01' } })
  context.state.postError = 409
  fireEvent.click(within(modal).getByRole('button', { name: 'Create task' }))
  await within(modal).findByText('Status is inactive.')
  context.state.postError = 0
  fireEvent.click(within(modal).getByRole('button', { name: 'Create task' }))
  await waitFor(() => expect(context.fetcher.mock.calls.filter(([, init]) => init?.method === 'POST')).toHaveLength(2))
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Create task' })).not.toBeInTheDocument())
})
