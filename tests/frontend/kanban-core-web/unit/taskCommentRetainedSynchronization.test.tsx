import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { TaskComments } from '@app/boards/TaskComments'
import { createTaskComment, getTaskComments, getTaskComment, updateTaskComment } from '@app/boards/taskCommentsApi'
import { saveAuthSession, clearAuthSession } from '@app/auth/authStorage'
import { ApiError } from '@app/lib/api'

vi.mock('@app/boards/taskCommentsApi', () => ({
  getTaskComments: vi.fn(), getTaskComment: vi.fn(), getTaskCommentRevisions: vi.fn(),
  createTaskComment: vi.fn(), updateTaskComment: vi.fn(), deleteTaskComment: vi.fn(), TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
}))

const first = { id: 'old', version: 1, authorUserId: 'author', content: 'Older page comment',
  authorDisplayName: 'Ada', authorUserName: 'ada', createdAt: '2026-10-21T01:00:00Z',
  updatedAt: '2026-10-21T01:00:00Z', isEdited: false, replyCount: 0 }
const posted = { ...first, id: 'posted', content: 'My new comment' }
type Snapshot = Awaited<ReturnType<typeof getTaskComment>>
describe('Retained task comment synchronization', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    clearAuthSession()
    saveAuthSession({ token: `header.${btoa(JSON.stringify({ sub: 'author' }))}.signature`, expiresAt: '2099-01-01T00:00:00Z', user: null })
    vi.mocked(getTaskComments).mockResolvedValue({ items: [first], nextCursor: 'next-page' })
  })
  async function beginPost() {
    let view!: ReturnType<typeof render>
    await act(async () => { view = render(<TaskComments boardId="board" taskId="task" canComment />) })
    await screen.findByText(first.content)
    await act(async () => {
      fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: posted.content } })
      fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    })
    return view
  }
  it('reconciles a retained post whose create response arrives after the notification', async () => {
    let finishCreate!: (value: typeof posted) => void
    vi.mocked(createTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishCreate = resolve }))
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, version: 2, content: 'Remote edit before create response' })
    const view = await beginPost()
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={2} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(3))
    await act(async () => finishCreate(posted))
    await screen.findByText('Remote edit before create response')
    await act(async () => {})
    expect(getTaskComment).toHaveBeenCalledTimes(1)
  })
  it('does not discard a newer remote snapshot because a local save completed during its read', async () => {
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = await beginPost()
    const row = (await screen.findByText(posted.content)).closest('li')!
    fireEvent.click(within(row).getByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'My saved version 2' } })
    let finishSave!: (value: Snapshot) => void
    vi.mocked(updateTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishSave = resolve }))
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await waitFor(() => expect(updateTaskComment).toHaveBeenCalledTimes(1))
    let finishRead!: (value: Snapshot) => void
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishRead = resolve }))
      .mockResolvedValue({ ...posted, version: 3, content: 'Remote version 3' })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
    await act(async () => finishSave({ ...posted, version: 2, content: 'My saved version 2' }))
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(2))
    await act(async () => finishRead({ ...posted, version: 3, content: 'Remote version 3' }))
    await screen.findByText('Remote version 3')
  })
  it.each(['comment', 'reply'].flatMap(kind => ['pending', 'failed'].map(refresh => [kind, refresh])))
    ('preserves a newer retained %s when a delayed save finishes and its refresh is %s', async (kind, refresh) => {
      vi.mocked(createTaskComment).mockResolvedValue(posted)
      let view!: ReturnType<typeof render>
      if (kind === 'reply') {
        vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => {
          if (parentId) return { items: [{ ...first, id: 'old-reply' }], nextCursor: 'next-replies' }
          return { items: [{ ...first, replyCount: 1 }], nextCursor: null }
        })
        await act(async () => { view = render(<TaskComments boardId="board" taskId="task" canComment />) })
        fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
        fireEvent.change(screen.getByLabelText('Reply to Ada'), { target: { value: posted.content } })
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true })) })
      } else {
        view = await beginPost()
      }
      const row = (await screen.findByText(posted.content)).closest('li')!
      fireEvent.click(within(row).getByRole('button', { name: 'Edit comment' }))
      fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'My saved version 2' } })
      let finishSave!: (value: Awaited<ReturnType<typeof updateTaskComment>>) => void
      vi.mocked(updateTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishSave = resolve }))
      fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
      await waitFor(() => expect(updateTaskComment).toHaveBeenCalledTimes(1))
      const newest = { ...posted, version: 3, content: 'Remote version 3', isEdited: true }
      let finishRefresh!: (value: Snapshot) => void
      vi.mocked(getTaskComment).mockResolvedValueOnce(newest).mockImplementation(() => {
        if (refresh === 'failed') {
          return Promise.reject(new ApiError({ status: 503, statusText: 'Unavailable', message: 'Offline' }))
        }
        return new Promise(resolve => { finishRefresh = resolve })
      })
      await act(async () => { view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />) })
      expect(getTaskComment).toHaveBeenCalledTimes(1)
      // The save committed version 2 before the remote edit, but its response arrives last.
      await act(async () => finishSave({ id: posted.id, content: 'My saved version 2', version: 2,
        updatedAt: posted.updatedAt, isEdited: true }))
      await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(2))
      expect(screen.getByText(newest.content)).toBeVisible()
      expect(screen.queryByText('My saved version 2')).not.toBeInTheDocument()
      let paginationLabel = 'Load more comments'
      if (kind === 'reply') paginationLabel = 'Load more replies'
      expect(screen.getByRole('button', { name: paginationLabel })).toBeVisible()
      if (refresh === 'failed') {
        const retry = await screen.findByRole('button', { name: 'Retry comment synchronization' })
        vi.mocked(getTaskComment).mockResolvedValue(newest)
        fireEvent.click(retry)
        await waitFor(() => expect(retry).not.toBeInTheDocument())
      } else {
        await act(async () => finishRefresh(newest))
      }
      expect(screen.getByText(newest.content)).toBeVisible()
    })
  it('shows a remote reply to a locally retained root outside the loaded pages', async () => {
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = await beginPost()
    await screen.findByText(posted.content)
    const reply = { ...first, id: 'remote-reply', content: 'Remote reply' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => parentId
      ? { items: [reply], nextCursor: null }
      : { items: [first], nextCursor: 'next-page' })
    // Root content/version stay unchanged when a reply is added; metadata must still refresh.
    vi.mocked(getTaskComment).mockResolvedValue({ id: posted.id, version: posted.version,
      content: posted.content, updatedAt: posted.updatedAt, isEdited: false, replyCount: 1 })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
    await act(async () => {})
    expect(screen.getByRole('button', { name: 'View 1 reply' })).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' }))
    await screen.findByText(reply.content)
    expect(screen.getByRole('button', { name: 'Load more comments' })).toBeVisible()
  })

  it('updates retained root reply counts after deletion without changing its version', async () => {
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = await beginPost()
    await screen.findByText(posted.content)
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, replyCount: 1 })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await screen.findByRole('button', { name: 'View 1 reply' })
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, replyCount: 0 })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={2} />)
    await waitFor(() => expect(screen.queryByRole('button', { name: 'View 1 reply' })).not.toBeInTheDocument())
    expect(screen.getByText(posted.content)).toBeVisible()
  })

  it('reconciles a reply whose create response arrives after its notifications', async () => {
    const root = { ...first, replyCount: 1 }
    const oldReply = { ...first, id: 'old-reply', content: 'Older reply' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => parentId
      ? { items: [oldReply], nextCursor: 'next-replies' }
      : { items: [root], nextCursor: null })
    let finishCreate!: (value: typeof posted) => void
    vi.mocked(createTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishCreate = resolve }))
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, version: 2, content: 'Newest reply' })
    let view!: ReturnType<typeof render>
    await act(async () => { view = render(<TaskComments boardId="board" taskId="task" canComment />) })
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    fireEvent.change(screen.getByLabelText('Reply to Ada'), { target: { value: posted.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await act(async () => {})
    await act(async () => finishCreate(posted))
    await screen.findByText('Newest reply')
    expect(screen.getByRole('button', { name: 'Load more replies' })).toBeVisible()
    expect(getTaskComment).toHaveBeenCalledTimes(1)
  })
})
