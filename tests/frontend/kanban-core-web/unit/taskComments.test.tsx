import { fireEvent, render, screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { TaskComments } from '@app/boards/TaskComments'
import { getTaskCommentRevisions, getTaskComments } from '@app/boards/taskCommentsApi'

vi.mock('@app/boards/taskCommentsApi', () => ({
  getTaskComments: vi.fn(),
  getTaskCommentRevisions: vi.fn(),
}))

const comment = {
  id: 'comment', authorUserId: 'author', content: 'Latest content',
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
    await screen.findByText('No comments yet.')
    expect(screen.queryByText('Original content')).not.toBeInTheDocument()
  })
})
