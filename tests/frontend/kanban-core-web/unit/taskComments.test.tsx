import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { TaskComments } from '@app/boards/TaskComments'
import { createTaskComment, getTaskCommentRevisions, getTaskComments } from '@app/boards/taskCommentsApi'

vi.mock('@app/boards/taskCommentsApi', () => ({
  getTaskComments: vi.fn(),
  getTaskCommentRevisions: vi.fn(),
  createTaskComment: vi.fn(),
  TASK_COMMENT_CONTENT_MAX_LENGTH: 4000,
}))

const comment = {
  id: 'comment', authorUserId: 'author', content: 'Latest content',
  authorDisplayName: 'Ada Lovelace', authorUserName: 'ada',
  createdAt: '2026-10-21T01:00:00Z', updatedAt: '2026-10-21T02:00:00Z', isEdited: true, replyCount: 1,
}

describe('Task comment history', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    vi.mocked(getTaskComments).mockResolvedValue({ items: [comment], nextCursor: null })
    vi.mocked(getTaskCommentRevisions).mockResolvedValue([
      { id: 'one', commentId: 'comment', content: 'Original content', editorUserId: 'author', revisionNumber: 1, replacedAt: comment.updatedAt },
      { id: 'two', commentId: 'comment', content: 'Second content', editorUserId: 'author', revisionNumber: 2, replacedAt: comment.updatedAt },
    ])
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
    expect(screen.queryByText('No comments yet.')).not.toBeInTheDocument()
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
    expect(screen.getByLabelText('Add a comment')).toHaveValue('')
    expect(screen.getAllByText(created.content)).toHaveLength(1)
    fireEvent.click(screen.getByRole('button', { name: 'Load more comments' }))
    await waitFor(() => expect(getTaskComments).toHaveBeenCalledWith('board', 'task', undefined, 'next'))
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    expect(screen.getAllByText(created.content)).toHaveLength(1)
    expect(screen.getByText('Older comment 0')).toBeInTheDocument()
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

  it('loads history on demand and preserves chronological order beside current content', async () => {
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View history' }))
    const history = await screen.findByRole('region', { name: 'Revision history' })
    await within(history).findByText('Original content')
    expect(within(history).getAllByRole('listitem').map(item => item.textContent)).toEqual([
      expect.stringContaining('Original content'), expect.stringContaining('Second content'),
    ])
    expect(screen.getByText('Latest content')).toBeInTheDocument()
    expect(getTaskCommentRevisions).toHaveBeenCalledWith('board', 'task', 'comment')
    fireEvent.click(screen.getByRole('button', { name: 'Hide history' }))
    expect(screen.queryByRole('region', { name: 'Revision history' })).not.toBeInTheDocument()
  })

  it('stacks only consecutive comments from the same author within a minute and keeps their history actions', async () => {
    const base = Date.parse('2026-10-21T01:00:00Z')
    const items = [
      { ...comment, id: 'first', content: 'First message', createdAt: new Date(base).toISOString() },
      { ...comment, id: 'second', content: 'Stacked message', createdAt: new Date(base + 10_000).toISOString() },
      { ...comment, id: 'other', authorUserId: 'other-author', authorDisplayName: 'Other author', content: 'Interruption', createdAt: new Date(base + 20_000).toISOString() },
      { ...comment, id: 'return', content: 'Returning author', createdAt: new Date(base + 30_000).toISOString() },
      { ...comment, id: 'later', content: 'After a minute', createdAt: new Date(base + 90_000).toISOString() },
    ]
    vi.mocked(getTaskComments).mockResolvedValue({ items, nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    await screen.findByText('Stacked message')
    expect(screen.getAllByText('Ada Lovelace')).toHaveLength(3)
    expect(screen.getByText('Other author')).toBeInTheDocument()
    const stacked = screen.getByText('Stacked message').closest('li')!
    expect(stacked).toHaveClass('task-comment-continued')
    expect(within(stacked).queryByText('AL')).not.toBeInTheDocument()
    expect(screen.getByText('After a minute').closest('li')).not.toHaveClass('task-comment-continued')
    fireEvent.click(within(stacked).getByRole('button', { name: 'View history' }))
    await screen.findByText('Original content')
    expect(getTaskCommentRevisions).toHaveBeenCalledWith('board', 'task', 'second')
  })

  it('continues a comment stack across pagination', async () => {
    vi.mocked(getTaskComments).mockResolvedValueOnce({ items: [comment], nextCursor: 'next' })
      .mockResolvedValueOnce({ items: [{ ...comment, id: 'next-comment', content: 'Continued on next page', createdAt: '2026-10-21T01:00:10Z' }], nextCursor: null })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Load more comments' }))
    await screen.findByText('Continued on next page')
    expect(screen.getAllByText('Ada Lovelace')).toHaveLength(1)
    expect(screen.getByText('Continued on next page').closest('li')).toHaveClass('task-comment-continued')
  })

  it('supports history for replies and comment pagination', async () => {
    vi.mocked(getTaskComments).mockImplementation(async (_board, _task, parent, cursor) => {
      if (parent) return { items: [{ ...comment, id: 'reply', content: 'Reply content', replyCount: 0 }], nextCursor: null }
      return cursor ? { items: [{ ...comment, id: 'later', content: 'Later comment' }], nextCursor: null }
        : { items: [comment], nextCursor: 'next' }
    })
    render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View replies (1)' }))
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

  it('clears history when switching tasks', async () => {
    const view = render(<TaskComments boardId="board" taskId="task" />)
    fireEvent.click(await screen.findByRole('button', { name: 'View history' }))
    await screen.findByText('Original content')
    vi.mocked(getTaskComments).mockResolvedValue({ items: [], nextCursor: null })
    view.rerender(<TaskComments boardId="board" taskId="other" />)
    await waitFor(() => expect(screen.queryByText('Loading comments...')).not.toBeInTheDocument())
    expect(screen.queryByText('Original content')).not.toBeInTheDocument()
  })
})
