import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { TaskComments } from '@app/boards/TaskComments'
import { createTaskComment, deleteTaskComment, getTaskComment, updateTaskComment, getTaskCommentRevisions, getTaskComments } from '@app/boards/taskCommentsApi'
import { ApiError } from '@app/lib/api'
import { saveAuthSession, clearAuthSession } from '@app/auth/authStorage'

vi.mock('@app/boards/taskCommentsApi', () => ({
  getTaskComments: vi.fn(),
  getTaskCommentRevisions: vi.fn(),
  createTaskComment: vi.fn(),
  getTaskComment: vi.fn(),
  updateTaskComment: vi.fn(),
  deleteTaskComment: vi.fn(),
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
}))

const comment = {
  id: 'comment', version: 1, authorUserId: 'author', content: 'Latest content',
  authorDisplayName: 'Ada Lovelace', authorUserName: 'ada',
  createdAt: '2026-10-21T01:00:00Z', updatedAt: '2026-10-21T02:00:00Z', isEdited: true, replyCount: 1,
}

describe('Task comment history', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    clearAuthSession()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [comment], nextCursor: null })
    vi.mocked(getTaskCommentRevisions).mockResolvedValue([
      { id: 'one', commentId: 'comment', content: 'Original content', editorUserId: 'author', revisionNumber: 1, replacedAt: comment.updatedAt },
      { id: 'two', commentId: 'comment', content: 'Second content', editorUserId: 'author', revisionNumber: 2, replacedAt: comment.updatedAt },
    ])
  })

  it.each(['modified', 'deleted'])('preserves an edited draft and notifies when synchronization finds it %s', async change => {
    authenticateAuthor()
    const view = render(<TaskComments boardId="board" taskId="task" canComment syncRevision={0} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Unsaved edit' } })
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'Unsent comment' } })
    if (change === 'deleted') {
      vi.mocked(getTaskComments).mockResolvedValue({ items: [], nextCursor: null })
      vi.mocked(getTaskComment).mockRejectedValue(new ApiError({ status: 404, statusText: 'Not Found', message: 'Missing' }))
    } else {
      vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, version: 2, content: 'Remote edit' }], nextCursor: null })
      vi.mocked(getTaskComment).mockResolvedValue({ ...comment, version: 2, content: 'Remote edit' })
    }
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await screen.findByText(change === 'deleted'
      ? /This comment was deleted or is no longer available/
      : /This comment changed in another session/)
    expect(screen.getByLabelText('Comment content')).toHaveValue('Unsaved edit')
    expect(screen.getByLabelText('Add a comment')).toHaveValue('Unsent comment')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
    expect(updateTaskComment).not.toHaveBeenCalled()
    expect(screen.getByRole('button', { name: 'Reload', exact: true })).toBeEnabled()
  })

  it('keeps comments and focus visible through a delayed synchronization failure and retry', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Latest content')
    const input = screen.getByLabelText('Add a comment')
    fireEvent.change(input, { target: { value: 'Keep this draft' } })
    input.focus()
    let rejectRefresh!: (error: Error) => void
    vi.mocked(getTaskComments).mockImplementationOnce(() => new Promise((_resolve, reject) => { rejectRefresh = reject }))
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    expect(screen.getByText('Latest content')).toBeVisible()
    expect(input).toHaveFocus()
    await act(async () => rejectRefresh(new Error('Offline')))
    expect(screen.getByText('Latest content')).toBeVisible()
    expect(input).toHaveValue('Keep this draft')
    fireEvent.click(screen.getByRole('button', { name: 'Retry comments' }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Retry comments' })).not.toBeInTheDocument())
    expect(input).toHaveValue('Keep this draft')
  })

  it('rejects an older page response after a newer synchronization', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" />)
    await screen.findByText('Latest content')
    let finishOld!: (page: { items: typeof comment[]; nextCursor: null }) => void
    vi.mocked(getTaskComments).mockImplementationOnce(() => new Promise(resolve => { finishOld = resolve }))
    view.rerender(<TaskComments boardId="board" taskId="task" syncRevision={1} />)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, content: 'Newest version', version: 3 }], nextCursor: null })
    view.rerender(<TaskComments boardId="board" taskId="task" syncRevision={2} />)
    await screen.findByText('Newest version')
    await act(async () => finishOld({ items: [{ ...comment, content: 'Stale version' }], nextCursor: null }))
    expect(screen.getByText('Newest version')).toBeVisible()
    expect(screen.queryByText('Stale version')).not.toBeInTheDocument()
  })

  it('refreshes loaded pages and expanded replies without losing pagination or a reply draft', async () => {
    const second = { ...comment, id: 'second', content: 'Second page', replyCount: 0 }
    const reply = { ...comment, id: 'reply', content: 'Old reply', replyCount: 0 }
    let latestReply = reply
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (parent) return { items: [latestReply], nextCursor: null }
      if (cursor) return { items: [second], nextCursor: null }
      return { items: [comment], nextCursor: 'next' }
    })
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Load more comments' }))
    await screen.findByText('Second page')
    fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' }))
    await screen.findByText('Old reply')
    fireEvent.click(screen.getAllByRole('button', { name: 'Reply to comment' })[0])
    fireEvent.change(screen.getByLabelText('Reply to Ada Lovelace'), { target: { value: 'Reply draft' } })
    latestReply = { ...reply, content: 'Updated reply', version: 2 }
    view.rerender(<TaskComments boardId="board" taskId="task" canComment syncRevision={1} />)
    await screen.findByText('Updated reply')
    expect(screen.getByText('Second page')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Hide replies' })).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByLabelText('Reply to Ada Lovelace')).toHaveValue('Reply draft')
    expect(screen.queryByRole('button', { name: 'Load more comments' })).not.toBeInTheDocument()
  })

  it('shows the author name and avatar placeholder with a relative date and full tooltip', async () => {
    const recent = new Date(Date.now() - 2 * 60_000).toISOString()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, createdAt: recent }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    await screen.findByText('Ada Lovelace')
    expect(screen.queryByText('author')).not.toBeInTheDocument()
    expect(screen.getByText('AL')).toHaveClass('task-comment-avatar')
    const timestamp = screen.getByText('2 minutes ago')
    expect(timestamp).toHaveAttribute('datetime', recent)
    expect(timestamp).toHaveAttribute('title', new Date(recent).toLocaleString(undefined, { dateStyle: 'full', timeStyle: 'long' }))
  })

  function authenticateAuthor() {
    saveAuthSession({ token: `header.${btoa(JSON.stringify({ sub: 'author' }))}.signature`, expiresAt: '2099-01-01T00:00:00Z', user: null })
  }

  it('renders Markdown safely in comments and revisions and edits the original source', async () => {
    authenticateAuthor()
    const source = '**Ready** ✅\n[Unsafe](javascript:alert%281%29)\n<script>alert(1)</script>'
    vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, content: source }], nextCursor: null })
    vi.mocked(getTaskCommentRevisions).mockResolvedValue([
      { id: 'one', commentId: 'comment', content: '*Earlier* 😀\n[History attack](javascript:alert%281%29)\n<img src=x onerror=alert(1)>\n<iframe src="https://evil.example"></iframe>', editorUserId: 'author', revisionNumber: 1, replacedAt: comment.updatedAt },
    ])
    const { container } = render(<TaskComments boardId="board" taskId="task" canComment />)
    expect((await screen.findByText('Ready')).tagName).toBe('STRONG')
    expect(screen.queryByRole('link', { name: 'Unsafe' })).not.toBeInTheDocument()
    expect(container.querySelector('script')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'View history' }))
    expect((await screen.findByText('Earlier')).tagName).toBe('EM')
    expect(screen.queryByRole('link', { name: 'History attack' })).not.toBeInTheDocument()
    expect(container.querySelector('script, img, iframe')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Close', exact: true }))
    fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
    expect(screen.getByLabelText('Comment content')).toHaveValue(source)
  })

  it('edits in the original comment row and restores its content on Cancel', async () => {
    authenticateAuthor()
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    const row = (await screen.findByText('Latest content')).closest('li')!
    fireEvent.click(within(row).getByRole('button', { name: 'Edit comment' }))
    const input = screen.getByLabelText('Comment content')
    expect(input.closest('li')).toBe(row)
    expect(input).toHaveValue('Latest content')
    expect(input).toHaveFocus()
    expect(within(row).queryByRole('button', { name: 'Edit comment' })).not.toBeInTheDocument()
    expect(within(row).queryByRole('button', { name: 'Delete comment' })).not.toBeInTheDocument()
    expect(within(row).queryByRole('button', { name: 'View history' })).not.toBeInTheDocument()
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(within(row).queryByText('Latest content', { selector: 'p' })).not.toBeInTheDocument()
    fireEvent.change(input, { target: { value: 'Unsaved inline edit' } })
    fireEvent.click(within(row).getByRole('button', { name: 'Cancel', exact: true }))
    expect(screen.queryByLabelText('Comment content')).not.toBeInTheDocument()
    expect(within(row).getByText('Latest content')).toBeInTheDocument()
    expect(within(row).getByRole('button', { name: 'Edit comment' })).toBeInTheDocument()
    expect(within(row).getByRole('button', { name: 'Delete comment' })).toBeInTheDocument()
    expect(within(row).getByRole('button', { name: 'View history' })).toBeInTheDocument()
    expect(updateTaskComment).not.toHaveBeenCalled()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
  })

  it('keeps an inline draft when another comment history is opened and dismissed with the keyboard', async () => {
    authenticateAuthor()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [comment, { ...comment, id: 'other', authorUserId: 'other', content: 'Other comment' }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    const input = screen.getByLabelText('Comment content')
    fireEvent.change(input, { target: { value: 'Draft while reading history' } })
    const historyButton = screen.getByRole('button', { name: 'View history' })
    historyButton.focus()
    fireEvent.click(historyButton)
    const history = screen.getByRole('dialog', { name: 'Revision history' })
    await within(history).findByText('Original content')
    expect(history).toHaveFocus()
    const close = within(history).getByRole('button', { name: 'Close', exact: true })
    fireEvent.keyDown(history, { key: 'Tab' })
    expect(close).toHaveFocus()
    fireEvent.keyDown(close, { key: 'Tab' })
    expect(close).toHaveFocus()
    fireEvent.keyDown(close, { key: 'Escape' })
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(historyButton).toHaveFocus()
    expect(input).toHaveValue('Draft while reading history')
    expect(input.closest('li')).not.toBeNull()
  })

  it('preserves an inline reply draft when its thread is hidden and reopened', async () => {
    authenticateAuthor()
    const root = { ...comment, authorUserId: 'other', content: 'Root comment' }
    const reply = { ...comment, id: 'reply', content: 'Reply content', replyCount: 0 }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => ({ items: [parentId ? reply : root], nextCursor: null }))
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Reply draft to keep' } })
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Reply draft to keep')
    expect(screen.getByLabelText('Comment content')).toBeVisible()
    expect(screen.getByLabelText('Comment content').closest('li')).toBeNull()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' }))
    await waitFor(() => expect(screen.getByLabelText('Comment content').closest('li')).not.toBeNull())
    expect(screen.getByLabelText('Comment content')).toHaveValue('Reply draft to keep')
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
  })

  it('previews the comment before deletion and closes without deleting', async () => {
    authenticateAuthor()
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const trigger = await screen.findByRole('button', { name: 'Delete comment' })
    trigger.focus()
    fireEvent.click(trigger)
    const dialog = screen.getByRole('dialog', { name: 'Delete comment' })
    expect(within(dialog).getByText('Are you sure you want to delete this comment?')).toBeInTheDocument()
    expect(within(dialog).getByText('Ada Lovelace')).toBeInTheDocument()
    expect(within(dialog).getByText('AL')).toHaveClass('task-comment-avatar')
    expect(within(dialog).getByText('Latest content')).toBeInTheDocument()
    expect(dialog.querySelector('time')).toHaveAttribute('datetime', comment.createdAt)
    expect(within(dialog).getAllByRole('button').map(button => button.textContent)).toEqual(['', 'Cancel', 'Delete'])
    fireEvent.click(within(dialog).getByRole('button', { name: 'Close delete confirmation' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(trigger).toHaveFocus()
    expect(deleteTaskComment).not.toHaveBeenCalled()
    fireEvent.click(trigger)
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel', exact: true }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(deleteTaskComment).not.toHaveBeenCalled()
  })

  it('keeps keyboard focus inside the delete dialog, including while deleting', async () => {
    authenticateAuthor()
    vi.mocked(deleteTaskComment).mockReturnValue(new Promise(() => {}))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const editButton = await screen.findByRole('button', { name: 'Delete comment' })
    editButton.focus()
    fireEvent.click(editButton)
    const dialog = screen.getByRole('dialog', { name: 'Delete comment' })
    const close = within(dialog).getByRole('button', { name: 'Close delete confirmation' })
    const deleteButton = within(dialog).getByRole('button', { name: 'Delete', exact: true })
    expect(dialog).toHaveFocus()
    fireEvent.keyDown(dialog, { key: 'Tab' })
    expect(close).toHaveFocus()
    fireEvent.keyDown(close, { key: 'Tab', shiftKey: true })
    expect(deleteButton).toHaveFocus()
    fireEvent.keyDown(deleteButton, { key: 'Tab' })
    expect(close).toHaveFocus()
    deleteButton.focus()
    fireEvent.click(deleteButton)
    expect(close).toBeDisabled()
    expect(dialog).toHaveFocus()
    expect(fireEvent.keyDown(dialog, { key: 'Tab' })).toBe(false)
    expect(dialog).toHaveFocus()
  })

  it('does not replace a conflicting draft when another comment edit is requested', async () => {
    authenticateAuthor()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [comment, { ...comment, id: 'other', content: 'Other comment' }], nextCursor: null })
    vi.mocked(updateTaskComment).mockRejectedValue(new ApiError({ status: 409, statusText: 'Conflict', message: 'Comment was modified by another session. Reload before trying again.' }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click((await screen.findAllByRole('button', { name: 'Edit comment' }))[0])
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Keep my conflicting draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText(/This comment changed/)
    const form = screen.getByRole('form', { name: 'Edit comment' })
    fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
    expect(screen.getByRole('form', { name: 'Edit comment' })).toBe(form)
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Comment content')).toHaveValue('Keep my conflicting draft')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
  })

  it('warns on browser unload until a conflicting comment draft is explicitly discarded', async () => {
    authenticateAuthor()
    vi.mocked(updateTaskComment).mockRejectedValue(new ApiError({ status: 409, statusText: 'Conflict', message: 'Comment was modified by another session. Reload before trying again.' }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const initialUnload = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(initialUnload)
    expect(initialUnload.defaultPrevented).toBe(false)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Keep on page' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText(/This comment changed/)
    const unload = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(unload)
    expect(unload.defaultPrevented).toBe(true)
    expect(screen.getByLabelText('Comment content')).toHaveValue('Keep on page')
    fireEvent.click(screen.getByRole('button', { name: 'Discard draft and close' }))
    const discardedUnload = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(discardedUnload)
    expect(discardedUnload.defaultPrevented).toBe(false)
  })

  it('uses the saved snapshot for subsequent edits when follow-up reads are unavailable', async () => {
    authenticateAuthor()
    const onPendingWorkChange = vi.fn()
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: null })
      .mockRejectedValue(new Error('List refresh unavailable'))
    vi.mocked(getTaskComment).mockRejectedValue(new Error('Comment read unavailable'))
    vi.mocked(updateTaskComment)
      .mockResolvedValueOnce({ ...comment, content: 'First saved edit', version: 2 })
      .mockResolvedValueOnce({ ...comment, content: 'Second saved edit', version: 3 })
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    for (const content of ['First saved edit', 'Second saved edit']) {
      fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
      fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: content } })
      expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
      fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
      await waitFor(() => {
        expect(screen.queryByLabelText('Comment content')).not.toBeInTheDocument()
        expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
      })
      expect(screen.getByText(content)).toBeInTheDocument()
      expect(screen.queryByText(/This comment changed/)).not.toBeInTheDocument()
    }
    expect(getTaskComment).not.toHaveBeenCalled()
    expect(updateTaskComment).toHaveBeenNthCalledWith(1, 'board', 'task', 'comment', 'First saved edit', 1)
    expect(updateTaskComment).toHaveBeenNthCalledWith(2, 'board', 'task', 'comment', 'Second saved edit', 2)
    expect(updateTaskComment).toHaveBeenCalledTimes(2)
  })

  it.each([false, true])('keeps consecutive reply edits current when reply refresh fails: %s', async failRefresh => {
    authenticateAuthor()
    const root = { ...comment, authorUserId: 'other', content: 'Root comment' }
    let reply = { ...comment, id: 'reply', content: 'Original reply', replyCount: 0 }
    let hasSaved = false
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => {
      if (parentId && hasSaved && failRefresh) throw new Error('Reply refresh failed')
      return { items: [{ ...(parentId ? reply : root) }], nextCursor: null }
    })
    vi.mocked(updateTaskComment).mockImplementation(async (_board, _task, _id, content, version) => {
      expect(version).toBe(reply.version)
      reply = { ...reply, content, version: version + 1 }
      hasSaved = true
      return { ...reply }
    })
    vi.mocked(getTaskComment).mockImplementation(async () => ({ ...reply }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    await screen.findByText('Original reply')

    for (const content of ['First reply edit', 'Second reply edit']) {
      fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
      expect(screen.queryByRole('button', { name: 'Edit comment' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Delete comment' })).not.toBeInTheDocument()
      fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: content } })
      fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
      await waitFor(() => expect(screen.queryByLabelText('Comment content')).not.toBeInTheDocument())
      expect(screen.getByText(content)).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Edit comment' })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Delete comment' })).toBeInTheDocument()
    }

    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(6))
    expect(updateTaskComment).toHaveBeenNthCalledWith(2, 'board', 'task', 'reply', 'Second reply edit', 2)
    fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Second reply edit')
    fireEvent.click(screen.getByRole('button', { name: 'Cancel', exact: true }))

    // A later server version must take precedence over the local saved snapshot.
    hasSaved = false
    reply = { ...reply, content: 'Edited in another tab', version: 4 }
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' }))
    await screen.findByText('Edited in another tab')
    fireEvent.click(screen.getByRole('button', { name: 'Edit comment' }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Edited in another tab')
  })

  it('preserves a stale edit on Cancel and reloads only on explicit Reload', async () => {
    authenticateAuthor()
    const onPendingWorkChange = vi.fn()
    vi.mocked(updateTaskComment).mockRejectedValueOnce(new ApiError({ status: 409, statusText: 'Conflict', message: 'Comment was modified by another session. Reload before trying again.' }))
    vi.mocked(getTaskComment).mockResolvedValue({ ...comment, content: 'Other tab edit', version: 2 })
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'My unsaved draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText(/This comment changed in another session/)
    expect(updateTaskComment).toHaveBeenCalledExactlyOnceWith('board', 'task', 'comment', 'My unsaved draft', 1)
    expect(screen.getByLabelText('Comment content')).toHaveValue('My unsaved draft')
    fireEvent.click(screen.getByRole('button', { name: 'Cancel', exact: true }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('My unsaved draft')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
    expect(getTaskComment).not.toHaveBeenCalled()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    fireEvent.click(screen.getByRole('button', { name: 'Review conflict' }))
    fireEvent.click(screen.getByRole('button', { name: 'Reload', exact: true }))
    await waitFor(() => expect(screen.getByLabelText('Comment content')).toHaveValue('Other tab edit'))
    vi.mocked(updateTaskComment).mockResolvedValue({ ...comment, content: 'Reviewed edit', version: 3 })
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Reviewed edit' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await waitFor(() => expect(screen.queryByLabelText('Comment content')).not.toBeInTheDocument())
    expect(updateTaskComment).toHaveBeenLastCalledWith('board', 'task', 'comment', 'Reviewed edit', 2)
    await waitFor(() => expect(onPendingWorkChange).toHaveBeenLastCalledWith(false))
  })

  it('preserves a draft when the comment was deleted and Reload confirms deletion', async () => {
    authenticateAuthor()
    const deleted = new ApiError({ status: 404, statusText: 'Not Found', message: 'Comment was deleted or does not exist.' })
    vi.mocked(updateTaskComment).mockRejectedValue(deleted)
    vi.mocked(getTaskComment).mockRejectedValue(deleted)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Keep this draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
    await screen.findByText(/This comment was deleted/)
    fireEvent.click(screen.getByRole('button', { name: 'Reload', exact: true }))
    await waitFor(() => expect(getTaskComment).toHaveBeenCalledOnce())
    expect(screen.getByLabelText('Comment content')).toHaveValue('Keep this draft')
    expect(screen.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
    expect(createTaskComment).not.toHaveBeenCalled()
  })

  it('requires reloading a stale deletion before another delete attempt', async () => {
    authenticateAuthor()
    vi.mocked(deleteTaskComment).mockRejectedValueOnce(new ApiError({ status: 409, statusText: 'Conflict', message: 'Comment was modified by another session. Reload before trying again.' }))
      .mockResolvedValueOnce(undefined)
    vi.mocked(getTaskComment).mockResolvedValue({ ...comment, content: 'Changed elsewhere', version: 2 })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Delete comment' }))
    fireEvent.click(screen.getByRole('button', { name: 'Delete', exact: true }))
    await screen.findByText(/This comment changed/)
    expect(screen.getAllByText('Latest content')).toHaveLength(2)
    expect(screen.getByRole('button', { name: 'Delete', exact: true })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: 'Reload', exact: true }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Delete', exact: true })).toBeEnabled())
    expect(within(screen.getByRole('dialog')).getByText('Changed elsewhere')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Delete', exact: true }))
    await waitFor(() => expect(screen.queryByText('Latest content')).not.toBeInTheDocument())
    expect(deleteTaskComment).toHaveBeenNthCalledWith(1, 'board', 'task', 'comment', 1)
    expect(deleteTaskComment).toHaveBeenNthCalledWith(2, 'board', 'task', 'comment', 2)
  })

  it('keeps pending edits protected when a separate new-comment draft is cleared', async () => {
    authenticateAuthor()
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'New draft' } })
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: '' } })
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    fireEvent.click(within(screen.getByRole('form', { name: 'Edit comment' })).getByRole('button', { name: 'Cancel' }))
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
  })

  it('hides mutations for another author', async () => {
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Latest content')
    expect(screen.queryByRole('button', { name: 'Edit comment' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete comment' })).not.toBeInTheDocument()
  })

  it('retains the editor draft when a page refresh removes the comment', async () => {
    authenticateAuthor()
    const created = { ...comment, id: 'new', content: 'New comment', replyCount: 0 }
    vi.mocked(createTaskComment).mockResolvedValue(created)
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Keep my draft' } })
    vi.mocked(getTaskComments).mockResolvedValue({ items: [created], nextCursor: null })
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'New comment' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    await waitFor(() => expect(screen.queryByText('Latest content')).not.toBeInTheDocument())
    expect(screen.getByLabelText('Comment content')).toHaveValue('Keep my draft')
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
  })

  it('falls back to username when the display name is empty', async () => {
    vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, authorDisplayName: '  ' }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    await screen.findByText('ada')
    expect(screen.getByText('AD')).toHaveClass('task-comment-avatar')
    expect(screen.queryByText('author')).not.toBeInTheDocument()
  })

  it('posts a trimmed comment once and refreshes the discussion', async () => {
    let resolvePost!: (value: typeof comment) => void
    vi.mocked(createTaskComment).mockReturnValue(new Promise(resolve => { resolvePost = resolve }))
    vi.mocked(getTaskComments).mockResolvedValue({ items: [], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    expect(screen.getByText('No comments yet.')).toBeInTheDocument()
    const input = screen.getByLabelText('Add a comment')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(input).toHaveAttribute('maxlength', '4000')
    expect(screen.getByRole('button', { name: 'Comment' })).toBeDisabled()
    fireEvent.change(input, { target: { value: '  New comment  ' } })
    fireEvent.submit(input.closest('form')!)
    fireEvent.submit(input.closest('form')!)
    expect(createTaskComment).toHaveBeenCalledExactlyOnceWith('board', 'task', 'New comment')
    expect(screen.getByRole('button', { name: 'Posting...' })).toBeDisabled()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [{ ...comment, content: 'New comment' }], nextCursor: null })
    await act(async () => resolvePost({ ...comment, content: 'New comment' }))
    await screen.findByText('New comment')
    expect(input).toHaveValue('')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('preserves a failed comment draft and allows retry', async () => {
    vi.mocked(createTaskComment).mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(comment)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'My draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await screen.findByRole('alert')
    expect(screen.getByLabelText('Add a comment')).toHaveValue('My draft')
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await waitFor(() => expect(screen.getByLabelText('Add a comment')).toHaveValue(''))
    expect(createTaskComment).toHaveBeenCalledTimes(2)
  })

  it('does not restore a stale pending-work flag after the comment form unmounts', async () => {
    let rejectPost!: (error: Error) => void
    vi.mocked(createTaskComment).mockReturnValue(new Promise((_resolve, reject) => { rejectPost = reject }))
    const onPendingWorkChange = vi.fn()
    const view = render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'Pending comment' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    view.unmount()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
    const callsAfterUnmount = onPendingWorkChange.mock.calls.length
    await act(async () => rejectPost(new Error('Late failure')))
    expect(onPendingWorkChange).toHaveBeenCalledTimes(callsAfterUnmount)
  })

  it('shows a newly posted comment beyond the first page and removes its duplicate when that page loads', async () => {
    const firstPage = Array.from({ length: 20 }, (_, index) => ({
      ...comment, id: `old-${index}`, content: `Older comment ${index}`, isEdited: false, replyCount: 0,
    }))
    const created = { ...comment, id: 'created', content: 'My newest comment', createdAt: '2026-10-21T03:00:00Z', isEdited: false, replyCount: 0 }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, _parent, cursor) => cursor
      ? { items: [created], nextCursor: null }
      : { items: firstPage, nextCursor: 'next' })
    vi.mocked(createTaskComment).mockResolvedValue(created)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Older comment 0')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: created.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await screen.findByText(created.content)
    expect(screen.queryByText('New comments', { exact: true })).not.toBeInTheDocument()
    expect(screen.getByLabelText('Add a comment')).toHaveValue('')
    expect(screen.getAllByText(created.content)).toHaveLength(1)
    fireEvent.click(screen.getByRole('button', { name: 'Load more comments' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledWith('board', 'task', undefined, 'next'))
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    expect(screen.getAllByText(created.content)).toHaveLength(1)
    expect(screen.getByText('Older comment 0')).toBeInTheDocument()
  })

  it('keeps the pagination button and comments mounted while the next page loads', async () => {
    let resolvePage!: (page: { items: typeof comment[]; nextCursor: null }) => void
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: 'next' })
      .mockReturnValueOnce(new Promise(resolve => { resolvePage = resolve }))
    render(<TaskComments boardId="board" taskId="task" />)
    const originalComment = await screen.findByText('Latest content')
    const button = screen.getByRole('button', { name: 'Load more comments' })
    button.focus()
    fireEvent.click(button)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    expect(screen.getByRole('button', { name: 'Load more comments' })).toBe(button)
    expect(button).toBeVisible()
    expect(button).toHaveAttribute('aria-disabled', 'true')
    expect(button).toHaveAttribute('aria-busy', 'true')
    expect(button).toHaveFocus()
    expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument()
    expect(screen.getByText('Latest content')).toBe(originalComment)
    fireEvent.click(button)
    expect(getTaskComments).toHaveBeenCalledTimes(2)
    await act(async () => resolvePage({ items: [{ ...comment, id: 'next-comment', content: 'Next page content' }], nextCursor: null }))
    expect(screen.getByText('Next page content')).toBeVisible()
    expect(screen.getByText('Latest content')).toBe(originalComment)
    expect(button).not.toBeInTheDocument()
  })

  it('keeps the same pagination button available after failure and retries without clearing comments', async () => {
    let rejectPage!: (error: Error) => void
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: 'next' })
      .mockReturnValueOnce(new Promise((_resolve, reject) => { rejectPage = reject }))
      .mockResolvedValueOnce({ items: [{ ...comment, id: 'next-comment', content: 'Retried page' }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    const originalComment = await screen.findByText('Latest content')
    const button = screen.getByRole('button', { name: 'Load more comments' })
    fireEvent.click(button)
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    await act(async () => rejectPage(new Error('offline')))
    expect(screen.getByRole('button', { name: 'Load more comments' })).toBe(button)
    expect(button).toBeEnabled()
    expect(button).toHaveAttribute('aria-disabled', 'false')
    expect(button).toHaveAttribute('aria-busy', 'false')
    expect(screen.getByRole('alert')).toHaveTextContent('Unable to reach KanbanCore')
    expect(screen.getByText('Latest content')).toBe(originalComment)
    fireEvent.click(button)
    expect(await screen.findByText('Retried page')).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(getTaskComments).toHaveBeenCalledTimes(3)
  })

  it('keeps a newly posted comment visible while loading the next page', async () => {
    let resolvePage!: (page: { items: typeof comment[]; nextCursor: null }) => void
    const created = { ...comment, id: 'created', content: 'My newest comment' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, _parent, cursor) => {
      if (cursor) return new Promise(resolve => { resolvePage = resolve })
      return { items: [comment], nextCursor: 'next' }
    })
    vi.mocked(createTaskComment).mockResolvedValue(created)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('Latest content')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: created.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    const postedComment = await screen.findByText(created.content, { selector: 'p' })
    fireEvent.click(screen.getByRole('button', { name: 'Load more comments' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledWith('board', 'task', undefined, 'next'))
    expect(screen.getByText(created.content)).toBe(postedComment)
    expect(postedComment).toBeVisible()
    await act(async () => resolvePage({ items: [created], nextCursor: null }))
    expect(screen.getAllByText(created.content)).toHaveLength(1)
  })

  it('keeps existing comments and open history mounted while refreshing after a post', async () => {
    let resolveRefresh!: (page: { items: typeof comment[]; nextCursor: null }) => void
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: null })
      .mockReturnValueOnce(new Promise(resolve => { resolveRefresh = resolve }))
    vi.mocked(createTaskComment).mockResolvedValue({ ...comment, id: 'new', content: 'New message' })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const originalElement = await screen.findByText('Latest content')
    fireEvent.click(screen.getByRole('button', { name: 'View history' }))
    const originalHistory = await screen.findByText('Original content')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'New message' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    expect(screen.getByText('Latest content')).toBe(originalElement)
    expect(screen.getByText('Original content')).toBe(originalHistory)
    expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument()
    await act(async () => resolveRefresh({ items: [comment, { ...comment, id: 'new', content: 'New message' }], nextCursor: null }))
    await screen.findByText('New message')
    expect(screen.getByText('Latest content')).toBe(originalElement)
    expect(screen.getByText('Original content')).toBe(originalHistory)
  })

  it('stops retaining a posted comment once a server page has confirmed it', async () => {
    const first = { ...comment, id: 'first-post', content: 'First post' }
    const second = { ...comment, id: 'second-post', content: 'Second post' }
    let serverItems: typeof comment[] = []
    vi.mocked(getTaskComments).mockImplementation(async () => ({ items: serverItems, nextCursor: null }))
    vi.mocked(createTaskComment).mockResolvedValueOnce(first).mockResolvedValueOnce(second)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    serverItems = [first]
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: first.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(2))
    await screen.findByText(first.content)
    // Simulate deletion in another session before posting again.
    serverItems = [second]
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: second.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await screen.findByText(second.content)
    await waitFor(() => expect(screen.queryByText(first.content)).not.toBeInTheDocument())
  })

  it('keeps comments visible when refreshing after a successful post fails', async () => {
    const created = { ...comment, id: 'created', content: 'New message' }
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: null })
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValueOnce({ items: [comment, created], nextCursor: null })
    vi.mocked(createTaskComment).mockResolvedValue(created)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const originalElement = await screen.findByText('Latest content')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'New message' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment' }))
    await screen.findByText('New message')
    fireEvent.click(await screen.findByRole('button', { name: 'Retry comments' }))
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
    expect(screen.getByText('Latest content')).toBe(originalElement)
    expect(screen.getAllByText('New message')).toHaveLength(1)
    expect(createTaskComment).toHaveBeenCalledTimes(1)
  })

  it('blocks blank submissions and commenting when permission is unavailable', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" canComment />)
    const input = screen.getByLabelText('Add a comment')
    fireEvent.change(input, { target: { value: '   ' } })
    fireEvent.submit(input.closest('form')!)
    expect(createTaskComment).not.toHaveBeenCalled()
    fireEvent.change(input, { target: { value: 'Keep this draft' } })
    view.rerender(<TaskComments boardId="board" taskId="task" canComment={false} />)
    expect(screen.getByLabelText('Add a comment')).toHaveValue('Keep this draft')
    expect(screen.getByRole('button', { name: 'Comment' })).toBeDisabled()
    fireEvent.submit(input.closest('form')!)
    expect(createTaskComment).not.toHaveBeenCalled()
    expect(screen.queryByRole('button', { name: 'Add comment' })).not.toBeInTheDocument()
  })

  it('loads history on demand in a modal with the newest dates first and no revision numbering', async () => {
    vi.mocked(getTaskCommentRevisions).mockResolvedValue([
      { id: 'one', commentId: 'comment', content: 'Original content', editorUserId: 'author', revisionNumber: 1, replacedAt: '2026-10-21T01:00:00Z' },
      { id: 'two', commentId: 'comment', content: 'Second content', editorUserId: 'author', revisionNumber: 2, replacedAt: '2026-10-21T02:00:00Z' },
    ])
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View history' }))
    const history = await screen.findByRole('dialog', { name: 'Revision history' })
    await within(history).findByText('Original content')
    expect(within(history).getAllByRole('listitem').map(item => item.textContent)).toEqual([
      expect.stringContaining('Second content'), expect.stringContaining('Original content'),
    ])
    expect(within(history).queryByText(/^Revision \d+$/)).not.toBeInTheDocument()
    expect(screen.getByText('Latest content')).toBeInTheDocument()
    expect(getTaskCommentRevisions).toHaveBeenCalledWith('board', 'task', 'comment')
    fireEvent.click(within(history).getByRole('button', { name: 'Close', exact: true }))
    expect(screen.queryByRole('dialog', { name: 'Revision history' })).not.toBeInTheDocument()
  })

  it('stacks only consecutive unedited comments from the same author within a minute', async () => {
    const base = Date.parse('2026-10-21T01:00:00Z')
    const items = [
      { ...comment, id: 'first', content: 'First message', createdAt: new Date(base).toISOString() },
      { ...comment, id: 'second', content: 'Stacked message', createdAt: new Date(base + 10_000).toISOString() },
      { ...comment, id: 'other', authorUserId: 'other-author', authorDisplayName: 'Other author', content: 'Interruption', createdAt: new Date(base + 20_000).toISOString() },
      { ...comment, id: 'return', content: 'Returning author', createdAt: new Date(base + 30_000).toISOString() },
      { ...comment, id: 'later', content: 'After a minute', createdAt: new Date(base + 90_000).toISOString() },
    ]
    vi.mocked(getTaskComments).mockResolvedValue({ items: items.map(item => ({ ...item, isEdited: false })), nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    await screen.findByText('Stacked message')
    expect(screen.getAllByText('Ada Lovelace')).toHaveLength(3)
    expect(screen.getByText('Other author')).toBeInTheDocument()
    const stacked = screen.getByText('Stacked message').closest('li')!
    expect(stacked).toHaveClass('task-comment-continued')
    expect(within(stacked).queryByText('AL')).not.toBeInTheDocument()
    expect(screen.getByText('After a minute').closest('li')).not.toHaveClass('task-comment-continued')
    expect(within(stacked).queryByRole('button', { name: 'View history' })).not.toBeInTheDocument()
  })

  it.each([false, true])('separates an edited comment and its following comment when already edited = %s', async (alreadyEdited) => {
    authenticateAuthor()
    const items = [
      { ...comment, id: 'first', content: 'First message', isEdited: false },
      { ...comment, id: 'second', content: 'Middle message', isEdited: alreadyEdited, createdAt: '2026-10-21T01:00:10Z' },
      { ...comment, id: 'third', content: 'Following message', isEdited: false, createdAt: '2026-10-21T01:00:20Z' },
    ]
    vi.mocked(getTaskComments).mockResolvedValue({ items, nextCursor: null })
    const edited = { ...items[1], content: 'Edited middle message', isEdited: true, version: 2 }
    vi.mocked(getTaskComment).mockResolvedValue(edited)
    vi.mocked(updateTaskComment).mockResolvedValue(edited)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    const middle = (await screen.findByText('Middle message')).closest('li')!
    if (!alreadyEdited) {
      expect(middle).toHaveClass('task-comment-continued')
      fireEvent.click(within(middle).getByRole('button', { name: 'Edit comment' }))
      fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: edited.content } })
      fireEvent.click(screen.getByRole('button', { name: 'Save', exact: true }))
      await screen.findByText(edited.content)
    }
    expect(middle).not.toHaveClass('task-comment-continued')
    expect(within(middle).getByText('Ada Lovelace')).toBeInTheDocument()
    expect(within(middle).getByRole('button', { name: 'View history' })).toBeInTheDocument()
    expect(screen.getByText('Following message').closest('li')).not.toHaveClass('task-comment-continued')
    expect(screen.getAllByText('Ada Lovelace')).toHaveLength(3)
  })

  it.each([false, true])('continues a comment stack across pagination only when the previous comment is unedited: edited = %s', async (isEdited) => {
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [{ ...comment, isEdited }], nextCursor: 'next' })
      .mockResolvedValueOnce({ items: [{ ...comment, id: 'next-comment', isEdited: false, content: 'Continued on next page', createdAt: '2026-10-21T01:00:10Z' }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Load more comments' }))
    await screen.findByText('Continued on next page')
    expect(screen.getAllByText('Ada Lovelace')).toHaveLength(isEdited ? 2 : 1)
    const row = screen.getByText('Continued on next page').closest('li')!
    expect(row.classList.contains('task-comment-continued')).toBe(!isEdited)
  })

  it('supports history for replies and comment pagination', async () => {
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (parent) return { items: [{ ...comment, id: 'reply', content: 'Reply content', replyCount: 0 }], nextCursor: null }
      return cursor ? { items: [{ ...comment, id: 'later', content: 'Later comment' }], nextCursor: null }
        : { items: [comment], nextCursor: 'next' }
    })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    const reply = (await screen.findByText('Reply content')).closest('li')!
    fireEvent.click(within(reply).getByRole('button', { name: 'View history' }))
    await screen.findByText('Original content')
    expect(getTaskCommentRevisions).toHaveBeenCalledWith('board', 'task', 'reply')
    fireEvent.click(screen.getByRole('button', { name: 'Load more comments' }))
    await screen.findByText('Later comment')
    expect(getTaskComments).toHaveBeenCalledWith('board', 'task', undefined, 'next')
  })

  it('shows history errors with retry and handles empty history', async () => {
    vi.mocked(getTaskCommentRevisions).mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce([])
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View history' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Retry history' }))
    await screen.findByText('No previous versions.')
  })

  it('posts a trimmed reply once to the root and keeps it visible if refresh fails', async () => {
    const root = { ...comment, isEdited: false, replyCount: 0 }
    const reply = { ...comment, id: 'new-reply', content: '**New reply**', replyCount: 0 }
    let resolvePost!: (value: typeof comment) => void
    vi.mocked(createTaskComment).mockReturnValue(new Promise(resolve => { resolvePost = resolve }))
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: parent ? [] : [root], nextCursor: null }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    const input = screen.getByLabelText('Reply to Ada Lovelace')
    expect(input).toHaveFocus()
    expect(within(screen.getByRole('region', { name: 'Replies to Ada Lovelace' })).getByLabelText('Reply to Ada Lovelace')).toBe(input)
    fireEvent.change(input, { target: { value: '  **New reply**  ' } })
    fireEvent.submit(input.closest('form')!)
    fireEvent.submit(input.closest('form')!)
    expect(createTaskComment).toHaveBeenCalledExactlyOnceWith('board', 'task', '**New reply**', 'comment')
    expect(screen.getByRole('button', { name: 'Cancel', exact: true })).toBeDisabled()
    vi.mocked(getTaskComments).mockRejectedValue(new Error('offline'))
    await act(async () => resolvePost(reply))
    expect((await screen.findByText('New reply')).tagName).toBe('STRONG')
    expect(screen.queryByLabelText('Reply to Ada Lovelace')).not.toBeInTheDocument()
    const replyRow = screen.getByText('New reply').closest('li')!
    expect(within(replyRow).queryByRole('button', { name: 'Reply to comment' })).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    fireEvent.click(screen.getByRole('button', { name: 'View replies', exact: true }))
    await screen.findByText('New reply')
  })

  it('preserves a reply draft through failure, collapse, permission loss and another thread selection', async () => {
    const other = { ...comment, id: 'other', authorDisplayName: 'Grace Hopper', content: 'Another thread' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: parent ? [] : [comment, other], nextCursor: null }))
    vi.mocked(createTaskComment).mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce({ ...comment, id: 'reply', content: 'Preserved reply', replyCount: 0 })
    const onPendingWorkChange = vi.fn()
    const view = render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click((await screen.findAllByRole('button', { name: 'Reply to comment' }))[0])
    const input = screen.getByLabelText('Reply to Ada Lovelace')
    fireEvent.change(input, { target: { value: 'Preserved reply' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    await screen.findByRole('alert')
    expect(input).toHaveValue('Preserved reply')
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    fireEvent.click(screen.getAllByRole('button', { name: 'Reply to comment' })[1])
    expect(screen.getByLabelText('Reply to Ada Lovelace')).toBe(input)
    expect(screen.queryByLabelText('Reply to Grace Hopper')).not.toBeInTheDocument()
    view.rerender(<TaskComments boardId="board" taskId="task" canComment={false} onPendingWorkChange={onPendingWorkChange} />)
    expect(input).toHaveValue('Preserved reply')
    expect(input).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Reply', exact: true })).toBeDisabled()
    expect(screen.queryByRole('button', { name: 'Reply to comment' })).not.toBeInTheDocument()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    view.rerender(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    await waitFor(() => expect(screen.queryByLabelText('Reply to Ada Lovelace')).not.toBeInTheDocument())
    expect(createTaskComment).toHaveBeenLastCalledWith('board', 'task', 'Preserved reply', 'comment')
  })

  it('opens the composer inside an existing thread and keeps it mounted when replies are collapsed', async () => {
    const reply = { ...comment, id: 'reply', content: 'Existing reply', replyCount: 0 }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: [parent ? reply : comment], nextCursor: null }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    const thread = await screen.findByRole('region', { name: 'Replies to Ada Lovelace' })
    await within(thread).findByText('Existing reply')
    fireEvent.click(screen.getByRole('button', { name: 'Reply to comment' }))
    const input = within(thread).getByLabelText('Reply to Ada Lovelace')
    expect(input).toHaveFocus()
    fireEvent.change(input, { target: { value: 'Inline thread draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    expect(within(thread).getByText('Existing reply')).not.toBeVisible()
    expect(within(thread).getByLabelText('Reply to Ada Lovelace')).toBe(input)
    expect(input).toHaveValue('Inline thread draft')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' })))
    expect(within(thread).getByText('Existing reply')).toBeVisible()
    expect(within(thread).getByLabelText('Reply to Ada Lovelace')).toBe(input)
  })

  it('clears reply pending work only when the reply is cancelled and preserves a separate comment draft', async () => {
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'Separate draft' } })
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    fireEvent.change(screen.getByLabelText('Reply to Ada Lovelace'), { target: { value: 'Reply draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Cancel', exact: true }))
    expect(screen.queryByLabelText('Reply to Ada Lovelace')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Add a comment')).toHaveValue('Separate draft')
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: '' } })
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
  })

  it('retains a reply draft when a background refresh removes its parent from the list', async () => {
    const onPendingWorkChange = vi.fn()
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: parent ? [] : [comment], nextCursor: null }))
    vi.mocked(createTaskComment).mockResolvedValue({ ...comment, id: 'new', content: 'Refresh trigger', replyCount: 0 })
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    const replyInput = screen.getByLabelText('Reply to Ada Lovelace')
    fireEvent.change(replyInput, { target: { value: 'Keep this reply' } })
    vi.mocked(getTaskComments).mockResolvedValue({ items: [], nextCursor: null })
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'Refresh trigger' } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    await screen.findByText('This thread is no longer visible. Your reply draft is preserved.')
    expect(screen.getByLabelText('Reply to Ada Lovelace')).toHaveValue('Keep this reply')
    expect(screen.getByText('This thread is no longer visible. Your reply draft is preserved.')).toBeInTheDocument()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
  })

  it('deduplicates a newly posted reply when its later page is loaded', async () => {
    const reply = { ...comment, id: 'first-reply', content: 'First reply', replyCount: 0 }
    const postedReply = { ...reply, id: 'posted-reply', content: 'Posted reply' }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (!parent) return { items: [comment], nextCursor: null }
      return cursor ? { items: [postedReply], nextCursor: null } : { items: [reply], nextCursor: 'next-replies' }
    })
    vi.mocked(createTaskComment).mockResolvedValue(postedReply)
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    fireEvent.change(screen.getByLabelText('Reply to Ada Lovelace'), { target: { value: 'Posted reply' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    await screen.findByText('Posted reply')
    expect(screen.getAllByText('Posted reply')).toHaveLength(1)
    fireEvent.click(screen.getByRole('button', { name: 'Load more replies' }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Load more replies' })).not.toBeInTheDocument())
    expect(screen.getAllByText('Posted reply')).toHaveLength(1)
    expect(screen.getAllByRole('button', { name: 'Reply to comment' })).toHaveLength(1)
  })

  it('loads replies on expansion and preserves the page and pagination control through delay and retry', async () => {
    const reply = { ...comment, id: 'reply', content: 'First reply', replyCount: 0 }
    let resolvePage!: (value: { items: typeof comment[]; nextCursor: null }) => void
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (!parent) return { items: [comment], nextCursor: null }
      if (!cursor) return { items: [reply], nextCursor: 'reply-page' }
      throw new Error('offline')
    })
    render(<TaskComments boardId="board" taskId="task" />)
    const expand = await screen.findByRole('button', { name: 'View 1 reply' })
    expect(getTaskComments).toHaveBeenCalledExactlyOnceWith('board', 'task', undefined, undefined)
    fireEvent.click(expand)
    const loadMore = await screen.findByRole('button', { name: 'Load more replies' })
    const firstReply = screen.getByText('First reply')
    fireEvent.click(loadMore)
    await screen.findByRole('alert')
    expect(screen.getByRole('button', { name: 'Load more replies' })).toBe(loadMore)
    expect(screen.getByText('First reply')).toBe(firstReply)
    vi.mocked(getTaskComments).mockReturnValueOnce(new Promise(resolve => { resolvePage = resolve }))
    fireEvent.click(loadMore)
    expect(loadMore).toHaveAttribute('aria-busy', 'true')
    expect(screen.getByText('First reply')).toBe(firstReply)
    await act(async () => resolvePage({ items: [{ ...reply, id: 'next-reply', content: 'Next reply' }], nextCursor: null }))
    await screen.findByText('Next reply')
    expect(getTaskComments).toHaveBeenLastCalledWith('board', 'task', 'comment', 'reply-page')
    expect(screen.queryByRole('button', { name: 'Load more replies' })).not.toBeInTheDocument()
  })

  it('shows the server message when replies block deletion without removing the comment', async () => {
    authenticateAuthor()
    vi.mocked(deleteTaskComment).mockRejectedValue(new ApiError({ status: 409, statusText: 'Conflict', message: 'A comment with replies cannot be deleted.' }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'Delete comment' }))
    const dialog = screen.getByRole('dialog', { name: 'Delete comment' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Delete', exact: true }))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('A comment with replies cannot be deleted.')
    expect(within(dialog).queryByRole('button', { name: 'Reload', exact: true })).not.toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel', exact: true }))
    expect(screen.getByText('Latest content')).toBeInTheDocument()
    expect(deleteTaskComment).toHaveBeenCalledExactlyOnceWith('board', 'task', 'comment', 1)
  })

  it.each([false, true])('reopens cached replies and pagination without remounting while refreshing, failure = %s', async failRefresh => {
    const reply = { ...comment, id: 'reply', content: 'Cached first reply', replyCount: 0 }
    let finishRefresh!: (value: { items: typeof comment[]; nextCursor: string }) => void
    let failPendingRefresh!: (reason: Error) => void
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (!parent) return { items: [comment], nextCursor: null }
      return cursor ? { items: [{ ...reply, id: 'next', content: 'Cached next reply' }], nextCursor: null }
        : { items: [reply], nextCursor: 'next' }
    })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Load more replies' }))
    const first = screen.getByText('Cached first reply')
    const next = await screen.findByText('Cached next reply')
    const toggle = screen.getByRole('button', { name: 'Hide replies' })
    toggle.focus()
    fireEvent.click(toggle)
    expect(first).not.toBeVisible()
    expect(next).not.toBeVisible()
    vi.mocked(getTaskComments).mockImplementation((_board, _task, _parent, cursor) => {
      if (cursor) return Promise.resolve({ items: [{ ...reply, id: 'next', content: 'Cached next reply' }], nextCursor: null })
      return new Promise((resolve, reject) => { finishRefresh = resolve; failPendingRefresh = reject })
    })
    fireEvent.click(toggle)
    expect(screen.getByText('Cached first reply')).toBe(first)
    expect(screen.getByText('Cached next reply')).toBe(next)
    expect(first).toBeVisible()
    expect(next).toBeVisible()
    expect(toggle).toHaveFocus()
    expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Load more replies' })).not.toBeInTheDocument()
    await act(async () => {
      if (failRefresh) failPendingRefresh(new Error('offline'))
      else finishRefresh({ items: [reply], nextCursor: 'next' })
    })
    expect(screen.getByText('Cached first reply')).toBe(first)
    expect(screen.getByText('Cached next reply')).toBe(next)
    if (failRefresh) expect(screen.getByRole('button', { name: 'Retry comments' })).toBeInTheDocument()
  })

  it('keeps the compact toggle stable during first reply loading and retains errors throughout retries', async () => {
    let rejectFirst!: (reason: Error) => void
    let resolveRetry!: (value: { items: typeof comment[]; nextCursor: null }) => void
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: null })
      .mockReturnValueOnce(new Promise((_resolve, reject) => { rejectFirst = reject }))
    render(<TaskComments boardId="board" taskId="task" />)
    const toggle = await screen.findByRole('button', { name: 'View 1 reply' })
    toggle.focus()
    fireEvent.click(toggle)
    expect(toggle).toHaveTextContent('View 1 reply')
    expect(toggle).toHaveAttribute('aria-busy', 'true')
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    expect(toggle).toHaveFocus()
    expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Replies to Ada Lovelace' })).not.toBeInTheDocument()
    await act(async () => rejectFirst(new Error('offline')))
    const retry = screen.getByRole('button', { name: 'Retry comments' })
    const alert = screen.getByRole('alert')
    vi.mocked(getTaskComments).mockReturnValueOnce(new Promise(resolve => { resolveRetry = resolve }))
    retry.focus()
    fireEvent.click(retry)
    expect(screen.getByRole('button', { name: 'Retry comments' })).toBe(retry)
    expect(screen.getByRole('alert')).toBe(alert)
    expect(retry).toHaveAttribute('aria-busy', 'true')
    expect(retry).toHaveFocus()
    expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument()
    await act(async () => resolveRetry({ items: [{ ...comment, id: 'reply', content: 'Recovered reply', replyCount: 0 }], nextCursor: null }))
    await screen.findByText('Recovered reply')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Hide replies' })).toBe(toggle)
  })

  it('defers collapsed thread refreshes until reopening after another comment is posted', async () => {
    const reply = { ...comment, id: 'reply', content: 'Retained reply', replyCount: 0 }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: [parent ? reply : comment], nextCursor: null }))
    vi.mocked(createTaskComment).mockResolvedValue({ ...comment, id: 'new', content: 'Another comment', replyCount: 0 })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    const retained = await screen.findByText('Retained reply')
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: 'Another comment' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true })))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledTimes(3))
    expect(vi.mocked(getTaskComments).mock.calls.filter(([, , parent]) => parent === 'comment')).toHaveLength(1)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' })))
    expect(screen.getByText('Retained reply')).toBe(retained)
    expect(retained).toBeVisible()
    expect(vi.mocked(getTaskComments).mock.calls.filter(([, , parent]) => parent === 'comment')).toHaveLength(2)
  })

  it.each([false, true])('preserves the thread choice when a pending parent moves into a server page, collapsed = %s', async collapsed => {
    const parent = { ...comment, id: 'new-parent', content: 'New parent comment', replyCount: 0, isEdited: false }
    const reply = { ...comment, id: 'new-reply', content: 'My posted reply', replyCount: 0, isEdited: false }
    let rootReads = 0
    let replyReads = 0
    let finishParentRefresh!: (value: { items: typeof comment[]; nextCursor: null }) => void
    let finishReplyPost!: (value: typeof comment) => void
    let finishRepliesRefresh!: (value: { items: typeof comment[]; nextCursor: null }) => void
    const repliesRefresh = new Promise<{ items: typeof comment[]; nextCursor: null }>(resolve => { finishRepliesRefresh = resolve })
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId) => {
      if (parentId) {
        replyReads++
        if (replyReads === 1) return { items: [], nextCursor: null }
        return repliesRefresh
      }
      rootReads++
      if (rootReads === 1) return { items: [], nextCursor: null }
      if (rootReads === 2) return new Promise(resolve => { finishParentRefresh = resolve })
      return { items: [{ ...parent, replyCount: 1 }], nextCursor: null }
    })
    vi.mocked(createTaskComment).mockResolvedValueOnce(parent)
      .mockReturnValueOnce(new Promise(resolve => { finishReplyPost = resolve }))
    const onPendingWorkChange = vi.fn()
    render(<TaskComments boardId="board" taskId="task" canComment onPendingWorkChange={onPendingWorkChange} />)
    await screen.findByText('No comments yet.')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: parent.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    fireEvent.change(screen.getByLabelText('Reply to Ada Lovelace'), { target: { value: reply.content } })
    const toggle = await screen.findByRole('button', { name: 'Hide replies' })
    if (collapsed) fireEvent.click(toggle)
    fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true }))
    await act(async () => finishParentRefresh({ items: [parent], nextCursor: null }))
    expect(screen.getAllByText(parent.content)).toHaveLength(1)
    expect(screen.getByLabelText('Reply to Ada Lovelace')).toHaveValue(reply.content)
    expect(screen.getByRole('button', { name: 'Posting...' })).toBeDisabled()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(true)
    await act(async () => finishReplyPost(reply))
    expect(createTaskComment).toHaveBeenLastCalledWith('board', 'task', reply.content, parent.id)
    expect(screen.queryByLabelText('Reply to Ada Lovelace')).not.toBeInTheDocument()
    expect(onPendingWorkChange).toHaveBeenLastCalledWith(false)
    if (collapsed) {
      expect(screen.getByText(reply.content)).not.toBeVisible()
      fireEvent.click(screen.getByRole('button', { name: 'View 1 reply' }))
    }
    expect(screen.getByRole('button', { name: 'Hide replies' })).toBeInTheDocument()
    expect(screen.getByText(reply.content)).toBeVisible()
    expect(screen.getAllByText(reply.content)).toHaveLength(1)
    await act(async () => finishRepliesRefresh({ items: [reply], nextCursor: null }))
    expect(screen.getByText(reply.content)).toBeVisible()
    expect(screen.getAllByText(reply.content)).toHaveLength(1)
  })

  it.each([false, true])('retains confirmed replies during later parent reconciliation and replacement failures, paginated = %s', async paginated => {
    const parent = { ...comment, id: 'new-parent', content: 'New parent comment', replyCount: 0, isEdited: false }
    const reply = { ...comment, id: 'new-reply', content: 'Confirmed reply', replyCount: 0, isEdited: false }
    const olderReplies = paginated ? Array.from({ length: 21 }, (_, index) => ({
      ...reply, id: `older-${index}`, content: `Older reply ${index + 1}`,
    })) : []
    let rootReads = 0
    let replyReads = 0
    let replyWasPosted = false
    let isReplacing = false
    let finishParentRefresh!: (value: { items: typeof comment[]; nextCursor: null }) => void
    type Page = { items: typeof comment[]; nextCursor: string | null }
    const replacements = new Map<string | undefined, { resolve: (page: Page) => void; reject: (reason: Error) => void }>()
    function replyPage(cursor?: string): Page {
      const replies = replyWasPosted ? [...olderReplies, reply] : olderReplies
      if (paginated && !cursor) return { items: replies.slice(0, 20), nextCursor: 'reply-next' }
      return { items: paginated ? replies.slice(20) : replies, nextCursor: null }
    }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parentId, cursor) => {
      if (parentId) {
        replyReads++
        if (isReplacing) return new Promise((resolve, reject) => { replacements.set(cursor, { resolve, reject }) })
        return replyPage(cursor)
      }
      rootReads++
      if (rootReads === 1) return { items: [], nextCursor: null }
      if (rootReads === 2) return new Promise(() => {})
      return new Promise(resolve => { finishParentRefresh = resolve })
    })
    vi.mocked(createTaskComment).mockImplementation(async (_board, _task, _content, parentId) => {
      if (!parentId) return parent
      replyWasPosted = true
      return reply
    })
    render(<TaskComments boardId="board" taskId="task" canComment />)
    await screen.findByText('No comments yet.')
    fireEvent.change(screen.getByLabelText('Add a comment'), { target: { value: parent.content } })
    fireEvent.click(screen.getByRole('button', { name: 'Comment', exact: true }))
    fireEvent.click(await screen.findByRole('button', { name: 'Reply to comment' }))
    if (paginated) {
      fireEvent.click(await screen.findByRole('button', { name: 'Load more replies' }))
      await screen.findByText('Older reply 21')
    } else {
      await screen.findByRole('button', { name: 'Hide replies' })
    }
    fireEvent.change(screen.getByLabelText('Reply to Ada Lovelace'), { target: { value: reply.content } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Reply', exact: true })))
    await waitFor(() => expect(replyReads).toBe(paginated ? 4 : 2))
    expect(screen.getByText(reply.content)).toBeVisible()
    // The server has confirmed the reply before its parent moves into the server-rendered list.
    isReplacing = true
    await act(async () => finishParentRefresh({ items: [{ ...parent, replyCount: olderReplies.length + 1 }], nextCursor: null }))
    expect(replacements.size).toBe(paginated ? 2 : 1)
    expect(screen.getByText(reply.content)).toBeVisible()
    expect(screen.getByRole('button', { name: 'Hide replies' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Load more replies' })).not.toBeInTheDocument()
    if (paginated) expect(screen.getByText('Older reply 21')).toBeVisible()
    await act(async () => replacements.get(undefined)!.reject(new Error('offline')))
    const retry = screen.getByRole('button', { name: 'Retry comments' })
    expect(screen.getByText(reply.content)).toBeVisible()
    retry.focus()
    fireEvent.click(retry)
    expect(retry).toHaveAttribute('aria-busy', 'true')
    expect(retry).toHaveFocus()
    expect(screen.getByText(reply.content)).toBeVisible()
    await act(async () => {
      for (const [cursor, request] of replacements) request.resolve(replyPage(cursor))
    })
    expect(screen.getAllByText(reply.content)).toHaveLength(1)
    expect(screen.getByText(reply.content)).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    if (paginated) expect(screen.getByText('Older reply 21')).toBeVisible()
  })

  it('clears history when switching tasks', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View history' }))
    await screen.findByText('Original content')
    vi.mocked(getTaskComments).mockResolvedValue({ items: [], nextCursor: null })
    view.rerender(<TaskComments boardId="board" taskId="other" />)
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    expect(screen.queryByText('Original content')).not.toBeInTheDocument()
  })

  it('keeps a collapsed reply editor accessible when another comment edit is requested', async () => {
    authenticateAuthor()
    const root = { ...comment, authorUserId: 'other', content: 'Root comment' }
    const other = { ...comment, id: 'other', content: 'Another authored comment', replyCount: 0 }
    const reply = { ...comment, id: 'reply', content: 'Editable reply', replyCount: 0 }
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent) => ({ items: parent ? [reply] : [root, other], nextCursor: null }))
    render(<TaskComments boardId="board" taskId="task" canComment />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 1 reply' }))
    const replyRow = (await screen.findByText('Editable reply')).closest('li')!
    fireEvent.click(within(replyRow).getByRole('button', { name: 'Edit comment' }))
    fireEvent.change(screen.getByLabelText('Comment content'), { target: { value: 'Keep my reply draft' } })
    fireEvent.click(screen.getByRole('button', { name: 'Hide replies' }))
    const otherRow = screen.getByText('Another authored comment').closest('li')!
    fireEvent.click(within(otherRow).getByRole('button', { name: 'Edit comment' }))
    const editor = screen.getByRole('form', { name: 'Edit comment' })
    expect(within(editor).getByLabelText('Comment content')).toBeVisible()
    expect(within(editor).getByLabelText('Comment content')).toHaveValue('Keep my reply draft')
    expect(within(editor).getByRole('button', { name: 'Save', exact: true })).toBeVisible()
    fireEvent.click(within(editor).getByRole('button', { name: 'Cancel', exact: true }))
    fireEvent.click(within(otherRow).getByRole('button', { name: 'Edit comment' }))
    expect(screen.getByLabelText('Comment content')).toHaveValue('Another authored comment')
    expect(screen.getByLabelText('Comment content')).toBeVisible()
  })

  it.each([false, true])('preserves loaded replies when a refreshed cursor shifts, replacement fails = %s', async failReplacement => {
    const replies = Array.from({ length: 22 }, (_, index) => ({
      ...comment, id: `reply-${index + 1}`, content: `Reply number ${index + 1}`, replyCount: 0,
    }))
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (!parent) return { items: [{ ...comment, replyCount: replies.length }], nextCursor: null }
      return cursor ? { items: replies.slice(20), nextCursor: null } : { items: replies.slice(0, 20), nextCursor: 'after-20' }
    })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View 22 replies' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Load more replies' }))
    const retained = await screen.findByText('Reply number 22')
    const retainedAction = within(retained.closest('li')!).getByRole('button', { name: 'View history' })
    const toggle = screen.getByRole('button', { name: 'Hide replies' })
    fireEvent.click(toggle)
    // Deleting an earlier reply moves number 21 onto the first page and changes its cursor.
    const refreshedFirstPage = replies.filter(reply => reply.id !== 'reply-10').slice(0, 20)
    let resolveReplacement!: (value: { items: typeof replies; nextCursor: null }) => void
    let rejectReplacement!: (reason: Error) => void
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, _parent, cursor) => {
      if (!cursor) return { items: refreshedFirstPage, nextCursor: 'after-21' }
      if (cursor === 'after-20') return { items: replies.slice(20), nextCursor: null }
      return new Promise((resolve, reject) => { resolveReplacement = resolve; rejectReplacement = reject })
    })
    fireEvent.click(toggle)
    retainedAction.focus()
    await act(async () => {})
    expect(getTaskComments).toHaveBeenLastCalledWith('board', 'task', 'comment', 'after-21')
    expect(screen.getByText('Reply number 22')).toBe(retained)
    expect(retained).toBeVisible()
    expect(retainedAction).toHaveFocus()
    expect(screen.getAllByText('Reply number 21')).toHaveLength(1)
    expect(screen.queryByRole('button', { name: 'Load more replies' })).not.toBeInTheDocument()
    if (failReplacement) {
      await act(async () => rejectReplacement(new Error('offline')))
      const retry = screen.getByRole('button', { name: 'Retry comments' })
      expect(screen.getByText('Reply number 22')).toBe(retained)
      fireEvent.click(retry)
      expect(retry).toHaveAttribute('aria-busy', 'true')
      expect(screen.getByText('Reply number 22')).toBe(retained)
    }
    await act(async () => resolveReplacement({ items: replies.slice(21), nextCursor: null }))
    expect(screen.getByText('Reply number 22')).toBe(retained)
    expect(retained).toBeVisible()
    expect(screen.getAllByText('Reply number 21')).toHaveLength(1)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})
