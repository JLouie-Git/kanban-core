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

const original = { id: 'comment', version: 1, authorUserId: 'author', content: 'Original content',
  authorDisplayName: 'Ada', authorUserName: 'ada', createdAt: '2026-10-21T01:00:00Z',
  updatedAt: '2026-10-21T01:00:00Z', isEdited: false, replyCount: 0 }
const second = { ...original, version: 2, content: 'Second version', isEdited: true }
const third = { ...original, version: 3, content: 'Third version', isEdited: true }
type CommentPage = Awaited<ReturnType<typeof getTaskComments>>
type CommentSnapshot = Awaited<ReturnType<typeof getTaskComment>>

describe('Task comment synchronization', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    clearAuthSession()
    saveAuthSession({ token: `header.${btoa(JSON.stringify({ sub: 'author' }))}.signature`, expiresAt: '2099-01-01T00:00:00Z', user: null })
    vi.mocked(getTaskComments).mockResolvedValue({ items: [original], nextCursor: null })
  })

  it('reports a changed comment when the editor opens during a notification refresh', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Original content')
    let finishPage!: (page: CommentPage) => void
    vi.mocked(getTaskComments).mockImplementationOnce(() => new Promise(resolve => { finishPage = resolve }))
    vi.mocked(getTaskComment).mockResolvedValue(second)
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Unsaved draft' } })
    await act(async () => finishPage({ items: [second], nextCursor: null }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Unsaved draft')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
  })

  it.each(['updated', 'deleted'])('retains a %s invalidation received while an explicit editor reload is pending', async change => {
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Draft to preserve' } })
    vi.mocked(getTaskComment).mockResolvedValue(second)
    vi.mocked(getTaskComments).mockResolvedValue({ items: [second], nextCursor: null })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await screen.findByText(/This comment changed in another session/)
    let finishReload!: (comment: CommentSnapshot) => void
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishReload = resolve }))
    fireEvent.click(screen.getByRole('button', { name: 'Reload', exact: true }))
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(2))
    if (change === 'updated') vi.mocked(getTaskComment).mockResolvedValue(third)
    else vi.mocked(getTaskComment).mockRejectedValue(new ApiError({ status: 404, statusText: 'Not Found', message: 'Deleted' }))
    vi.mocked(getTaskComments).mockResolvedValue({ items: change === 'updated' ? [third] : [], nextCursor: null })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={2} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(3))
    await act(async () => finishReload(second))
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(3))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Draft to preserve')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
  })

  it.each(['updated', 'deleted'])('reconciles locally posted comments beyond the loaded pages when remotely %s', async change => {
    const posted = { ...original, id: 'posted', content: 'Locally posted content' }
    const changed = { ...posted, content: 'Remotely updated content', version: 2 }
    vi.mocked(getTaskComments).mockResolvedValue({ items: [original], nextCursor: 'next-page' })
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Original content')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: posted.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    await screen.findByText(posted.content)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    if (change === 'updated') vi.mocked(getTaskComment).mockResolvedValue(changed)
    else vi.mocked(getTaskComment).mockRejectedValue(new ApiError({ status: 404, statusText: 'Not Found', message: 'Deleted' }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(3))
    await act(async () => {})
    expect(screen.queryByText(posted.content)).not.toBeInTheDocument()
    if (change === 'updated') expect(screen.getByText(changed.content)).toBeVisible()
  })

  it.each(['updated', 'deleted'])('reconciles a locally posted reply beyond loaded thread pages when remotely %s', async change => {
    const oldReply = { ...original, id: 'old-reply', content: 'Older reply' }
    const posted = { ...original, id: 'posted-reply', content: 'My retained reply' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => parentId
      ? { items: [oldReply], nextCursor: 'reply-page' }
      : { items: [{ ...original, replyCount: 2 }], nextCursor: null })
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    fireEvent.change(screen.getByLabelText('Reply to Ada'), { target: { value: posted.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    await screen.findByText(posted.content)
    if (change === 'updated') vi.mocked(getTaskComment).mockResolvedValue({ ...posted, version: 2, content: 'Remote reply' })
    else vi.mocked(getTaskComment).mockRejectedValue(new ApiError({ status: 404, statusText: 'Not Found', message: 'Deleted' }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(screen.queryByText(posted.content)).not.toBeInTheDocument())
    if (change === 'updated') expect(screen.getByText('Remote reply')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Hide replies' })).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByRole('button', { name: 'Load more replies' })).toBeVisible()
  })

  async function postBeyondLoadedPage() {
    const posted = { ...original, id: 'posted', content: 'Retained comment' }
    vi.mocked(getTaskComments).mockResolvedValue({ items: [original], nextCursor: 'next-page' })
    vi.mocked(createTaskComment).mockResolvedValue(posted)
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Original content')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: posted.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    await screen.findByText(posted.content)
    return { view, posted }
  }

  it('preserves retained comments, drafts, and focus through a failed synchronization and retry', async () => {
    const { view, posted } = await postBeyondLoadedPage()
    const input = screen.getByLabelText('Add a comment')
    fireEvent.change(input, { target: { value: 'Unsent draft' } })
    input.focus()
    let failRead!: (error: Error) => void
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise((_resolve, reject) => { failRead = reject }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
    expect(input).toHaveFocus()
    expect(screen.getByText(posted.content)).toBeVisible()
    await act(async () => failRead(new Error('Offline')))
    const retry = await screen.findByRole('button', { name: 'Retry comment synchronization' })
    expect(input).toHaveValue('Unsent draft')
    expect(screen.getByText(posted.content)).toBeVisible()
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, version: 2, content: 'Updated on retry' })
    fireEvent.click(retry)
    await screen.findByText('Updated on retry')
    expect(screen.queryByRole('button', { name: 'Retry comment synchronization' })).not.toBeInTheDocument()
    expect(input).toHaveValue('Unsent draft')
  })

  it('ignores an older retained-comment read after a newer hint has been reconciled', async () => {
    const { view, posted } = await postBeyondLoadedPage()
    let finishOlder!: (snapshot: CommentSnapshot) => void
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishOlder = resolve }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, version: 3, content: 'Newest retained comment' })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={2} />)
    await screen.findByText('Newest retained comment')
    await act(async () => finishOlder({ ...posted, version: 2, content: 'Older retained comment' }))
    expect(screen.getByText('Newest retained comment')).toBeVisible()
    expect(screen.queryByText('Older retained comment')).not.toBeInTheDocument()
  })

  it('does not replace a locally saved retained comment with an earlier synchronization response', async () => {
    const { view, posted } = await postBeyondLoadedPage()
    let finishOlder!: (snapshot: CommentSnapshot) => void
    // The retained-post read stays pending; the editor separately verifies its baseline.
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise(resolve => { finishOlder = resolve }))
      .mockResolvedValue(posted)
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
    const row = screen.getByText(posted.content).closest('li')!
    fireEvent.click(within(row).getByRole('button', { name: 'Edit comment' }))
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(2))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'My saved edit' } })
    vi.mocked(updateTaskComment).mockImplementation(async () => {
      const saved = { ...posted, version: 3, content: 'My saved edit' }
      vi.mocked(getTaskComment).mockResolvedValue(saved)
      return saved
    })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText('My saved edit')
    await act(async () => finishOlder({ ...posted, version: 2, content: 'Stale remote edit' }))
    expect(screen.getByText('My saved edit')).toBeVisible()
    expect(screen.queryByText('Stale remote edit')).not.toBeInTheDocument()
  })

  it.each(['added', 'deleted'].flatMap(change => ['pending', 'failed'].map(outcome => [change, outcome])))
    ('preserves reply metadata when a reply is %s during editing and the save refresh is %s', async (change, outcome) => {
      const root = { ...original, replyCount: change === 'added' ? 0 : 1 }
      const replyCount = change === 'added' ? 1 : 0
      vi.mocked(getTaskComments).mockResolvedValue({ items: [root], nextCursor: null })
      let view!: ReturnType<typeof render>
      await act(async () => { view = render(<TaskComments boardId="board" taskId="task" canComment />) })
      fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
      fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Saved parent edit' } })
      vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...root, replyCount }], nextCursor: null })
      vi.mocked(getTaskComment).mockResolvedValue({ ...root, replyCount })
      view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
      await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(1))
      await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
      const replyToggle = screen.queryByRole('button', { name: 'View 1 reply' })
      if (change === 'added') expect(replyToggle).toBeVisible()
      else expect(replyToggle).not.toBeInTheDocument()
      expect(screen.getByLabelText('Comment content')).toHaveValue('Saved parent edit')
      expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeEnabled()

      let finishRefresh!: (page: CommentPage) => void
      let failRefresh!: (error: Error) => void
      vi.mocked(getTaskComments).mockImplementationOnce(() => new Promise((resolve, reject) => {
        finishRefresh = resolve
        failRefresh = reject
      }))
      // PUT returns saved content/version only; the draft's older reply count must not be used.
      vi.mocked(updateTaskComment).mockResolvedValue({ id: root.id, content: 'Saved parent edit', version: 2,
        updatedAt: '2026-10-21T02:00:00Z', isEdited: true })
      fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
      await screen.findByText('Saved parent edit')
      await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(3))
      function expectReplyMetadata() {
        if (change === 'added') {
          expect(screen.getByRole('button', { name: 'View 1 reply' })).toBe(replyToggle)
          expect(replyToggle).toBeVisible()
        } else {
          expect(screen.queryByRole('button', { name: 'View 1 reply' })).not.toBeInTheDocument()
        }
      }
      expectReplyMetadata()
      const savedRoot = { ...root, content: 'Saved parent edit', version: 2, isEdited: true, replyCount }
      if (outcome === 'failed') {
        await act(async () => failRefresh(new Error('Offline')))
        const retry = await screen.findByRole('button', { name: 'Retry comments' })
        expectReplyMetadata()
        vi.mocked(getTaskComments).mockResolvedValue({ items: [savedRoot], nextCursor: null })
        fireEvent.click(retry)
        await waitFor(() => expect(screen.queryByRole('button', { name: 'Retry comments' })).not.toBeInTheDocument())
      } else {
        await act(async () => finishRefresh({ items: [savedRoot], nextCursor: null }))
      }
      expectReplyMetadata()
      expect(updateTaskComment).toHaveBeenCalledWith('board', 'task', root.id, 'Saved parent edit', root.version)
    })

  it.each(['pending', 'failed'])('preserves a retained parent reply count when save reconciliation is %s', async outcome => {
    const { view, posted } = await postBeyondLoadedPage()
    const row = screen.getByText(posted.content).closest('li')!
    fireEvent.click(within(row).getByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Saved retained parent' } })
    vi.mocked(getTaskComment).mockResolvedValue({ ...posted, replyCount: 1 })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    const toggle = await screen.findByRole('button', { name: 'View 1 reply' })
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(2))
    let finishSnapshot!: (snapshot: CommentSnapshot) => void
    let failSnapshot!: (error: Error) => void
    vi.mocked(getTaskComment).mockImplementationOnce(() => new Promise((resolve, reject) => {
      finishSnapshot = resolve
      failSnapshot = reject
    }))
    vi.mocked(updateTaskComment).mockResolvedValue({ id: posted.id, content: 'Saved retained parent', version: 2,
      updatedAt: '2026-10-21T02:00:00Z', isEdited: true })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText('Saved retained parent')
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledTimes(3))
    expect(screen.getByRole('button', { name: 'View 1 reply' })).toBe(toggle)
    const saved = { ...posted, content: 'Saved retained parent', version: 2, isEdited: true, replyCount: 1 }
    if (outcome === 'failed') {
      await act(async () => failSnapshot(new Error('Offline')))
      const retry = await screen.findByRole('button', { name: 'Retry comment synchronization' })
      expect(screen.getByRole('button', { name: 'View 1 reply' })).toBe(toggle)
      vi.mocked(getTaskComment).mockResolvedValue(saved)
      fireEvent.click(retry)
      await waitFor(() => expect(screen.queryByRole('button', { name: 'Retry comment synchronization' })).not.toBeInTheDocument())
    } else {
      await act(async () => finishSnapshot(saved))
    }
    expect(screen.getByRole('button', { name: 'View 1 reply' })).toBe(toggle)
    expect(screen.getByRole('button', { name: 'Load more comments' })).toBeVisible()
  })

})
