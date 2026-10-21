import { useCallback, useState } from 'react'
import { useRequestQuery } from '../lib/requestState'
import { getTaskCommentRevisions, getTaskComments, type TaskComment } from './taskCommentsApi'

type TaskScope = { boardId: string; taskId: string }

function CommentHistory({ boardId, taskId, commentId }: TaskScope & { commentId: string }) {
  const load = useCallback(() => getTaskCommentRevisions(boardId, taskId, commentId), [boardId, taskId, commentId])
  const { data, error, isLoading, reload } = useRequestQuery({ load })
  let content
  if (isLoading) {
    content = <p role="status">Loading revision history...</p>
  } else if (error) {
    content = <div role="alert">{error} <button type="button" onClick={() => void reload()}>Retry history</button></div>
  } else if (data?.length) {
    content = (
      <ol>{data.map(revision => (
        <li key={revision.id}>
          <p>Revision {revision.revisionNumber} · Edited by {revision.editorUserId} · {new Date(revision.replacedAt).toLocaleString()}</p>
          <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{revision.content}</p>
        </li>
      ))}</ol>
    )
  } else {
    content = <p>No previous versions.</p>
  }
  return (
    <section aria-label="Revision history">
      <h4>Revision history</h4>
      {content}
    </section>
  )
}

function CommentItem({ boardId, taskId, comment, isReply }: TaskScope & { comment: TaskComment; isReply: boolean }) {
  const [historyOpen, setHistoryOpen] = useState(false)
  const [repliesOpen, setRepliesOpen] = useState(false)
  return (
    <li>
      <p>{comment.authorUserId} · {new Date(comment.createdAt).toLocaleString()}{comment.isEdited ? ' · Edited' : ''}</p>
      <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{comment.content}</p>
      {comment.isEdited ? (
        <button type="button" className="secondary-button" aria-expanded={historyOpen} onClick={() => setHistoryOpen(!historyOpen)}>
          {historyOpen ? 'Hide history' : 'View history'}
        </button>
      ) : null}
      {historyOpen ? <CommentHistory boardId={boardId} taskId={taskId} commentId={comment.id} /> : null}
      {!isReply && comment.replyCount > 0 ? (
        <>
          <button type="button" className="secondary-button" aria-expanded={repliesOpen} onClick={() => setRepliesOpen(!repliesOpen)}>
            {repliesOpen ? 'Hide replies' : `View replies (${comment.replyCount})`}
          </button>
          {repliesOpen ? <CommentList boardId={boardId} taskId={taskId} parentId={comment.id} /> : null}
        </>
      ) : null}
    </li>
  )
}

function CommentList({ boardId, taskId, parentId, cursor }: TaskScope & { parentId?: string; cursor?: string }) {
  const [showNext, setShowNext] = useState(false)
  const load = useCallback(() => getTaskComments(boardId, taskId, parentId, cursor), [boardId, taskId, parentId, cursor])
  const { data, error, isLoading, reload } = useRequestQuery({ load })
  if (isLoading) return <p role="status">Loading comments...</p>
  if (error) return <div role="alert">{error} <button type="button" onClick={() => void reload()}>Retry comments</button></div>
  let nextPage = null
  if (data?.nextCursor) {
    if (showNext) {
      nextPage = <CommentList key={data.nextCursor} boardId={boardId} taskId={taskId} parentId={parentId} cursor={data.nextCursor} />
    } else {
      nextPage = <button type="button" className="secondary-button" onClick={() => setShowNext(true)}>Load more comments</button>
    }
  }
  return (
    <>
      {data?.items.length ? (
        <ul>{data.items.map(comment => <CommentItem key={comment.id} boardId={boardId} taskId={taskId} comment={comment} isReply={Boolean(parentId)} />)}</ul>
      ) : <p>{parentId ? 'No replies.' : 'No comments yet.'}</p>}
      {nextPage}
    </>
  )
}

export function TaskComments({ boardId, taskId }: TaskScope) {
  return (
    <section className="task-details-section" aria-label="Comments">
      <h3>Comments</h3>
      <CommentList key={`${boardId}:${taskId}`} boardId={boardId} taskId={taskId} />
    </section>
  )
}
