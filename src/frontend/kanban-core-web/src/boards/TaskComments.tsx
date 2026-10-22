import { createContext, useCallback, useContext, useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { toReadableRequestError, useRequestQuery } from '../lib/requestState'
import { createTaskComment, getTaskCommentRevisions, getTaskComments, TASK_COMMENT_CONTENT_MAX_LENGTH, type TaskComment } from './taskCommentsApi'
import { getCommentAuthorName, getCommentTimeLabel, shouldStackComments } from './commentPresentation'

type TaskScope = { boardId: string; taskId: string }
type CommentWorkChangeHandler = (hasPendingWork: boolean) => void
const CommentClock = createContext(0)
const COMMENT_TIME_REFRESH_MS = 60_000

function CommentIdentity({ displayName, userName, timestamp, edited = false, children }: {
  displayName?: string | null
  userName?: string | null
  timestamp: string
  edited?: boolean
  children?: ReactNode
}) {
  const now = useContext(CommentClock)
  const name = getCommentAuthorName(displayName, userName)
  const words = name.split(/\s+/)
  const initials = (words.length >= 2 ? `${words[0][0]}${words[1][0]}` : name.slice(0, 2)).toUpperCase()
  const fullDate = new Date(timestamp).toLocaleString(undefined, { dateStyle: 'full', timeStyle: 'long' })
  return (
    <div className="task-comment-identity">
      <span className="member-avatar task-comment-avatar" aria-hidden="true">{initials}</span>
      <div className="task-comment-meta">
        <strong>{name}</strong>
        <span><time dateTime={timestamp} title={fullDate}>{getCommentTimeLabel(timestamp, now)}</time>{edited ? ' · Edited' : ''}</span>
      </div>
      {children}
    </div>
  )
}

function AddCommentForm({ boardId, taskId, canComment, onCreated, onPendingWorkChange }: TaskScope & {
  canComment: boolean
  onCreated: (comment: TaskComment) => void
  onPendingWorkChange?: CommentWorkChangeHandler
}) {
  const [content, setContent] = useState('')
  const [error, setError] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)
  const pending = useRef(false)
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
      onPendingWorkChange?.(false)
    }
  }, [onPendingWorkChange])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current || !canComment) return
    const trimmed = content.trim()
    if (!trimmed || trimmed.length > TASK_COMMENT_CONTENT_MAX_LENGTH) {
      setError(`Enter a comment between 1 and ${TASK_COMMENT_CONTENT_MAX_LENGTH} characters.`)
      return
    }
    pending.current = true
    onPendingWorkChange?.(true)
    setIsSubmitting(true)
    setError('')
    let didPost = false
    try {
      const created = await createTaskComment(boardId, taskId, trimmed)
      didPost = true
      setContent('')
      onCreated(created)
    } catch (requestError) {
      setError(toReadableRequestError(requestError))
    } finally {
      pending.current = false
      setIsSubmitting(false)
      if (mounted.current) onPendingWorkChange?.(!didPost && Boolean(content.trim()))
    }
  }

  if (!canComment && !content && !isSubmitting) return null

  return (
    <form className="task-comment-form" onSubmit={event => void submit(event)}>
      <div className="form-field">
        <label htmlFor="new-task-comment">Add a comment</label>
        <textarea id="new-task-comment" value={content} maxLength={TASK_COMMENT_CONTENT_MAX_LENGTH}
          placeholder="Write a comment..." rows={4}
          disabled={isSubmitting || !canComment} onChange={event => {
            const nextContent = event.target.value
            setContent(nextContent)
            onPendingWorkChange?.(Boolean(nextContent.trim()) || pending.current)
          }} aria-describedby="comment-length" />
      </div>
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {!canComment ? <p role="alert">Commenting is unavailable. Your draft is preserved.</p> : null}
      <div className="task-comment-form-footer">
        <small id="comment-length">{content.length} / {TASK_COMMENT_CONTENT_MAX_LENGTH}</small>
        <button type="submit" className="primary-action-button" disabled={isSubmitting || !canComment || !content.trim()}>{isSubmitting ? 'Posting...' : 'Comment'}</button>
      </div>
    </form>
  )
}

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
          <p>Revision {revision.revisionNumber}</p>
          <CommentIdentity displayName={revision.editorDisplayName} userName={revision.editorUserName} timestamp={revision.replacedAt} />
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

function CommentItem({ boardId, taskId, comment, isReply, continued }: TaskScope & { comment: TaskComment; isReply: boolean; continued: boolean }) {
  const [historyOpen, setHistoryOpen] = useState(false)
  const [repliesOpen, setRepliesOpen] = useState(false)
  return (
    <li className={continued ? 'task-comment-continued' : undefined}>
      {continued ? (
        <div className="task-comment-continuation" aria-label={getCommentAuthorName(comment.authorDisplayName, comment.authorUserName)}>
          <p className="task-comment-content" title={new Date(comment.createdAt).toLocaleString(undefined, { dateStyle: 'full', timeStyle: 'long' })}>
            {comment.content}{comment.isEdited ? <small className="task-comment-edited"> · Edited</small> : null}
          </p>
        </div>
      ) : <CommentIdentity displayName={comment.authorDisplayName} userName={comment.authorUserName} timestamp={comment.createdAt} edited={comment.isEdited}>
        <p className="task-comment-content">{comment.content}</p>
      </CommentIdentity>}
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

function CommentEntries({ boardId, taskId, items, previousComment, isReply }: TaskScope & {
  items: TaskComment[]
  previousComment?: TaskComment
  isReply: boolean
}) {
  if (!items.length) return null
  return (
    <ul className={`task-comment-list${shouldStackComments(previousComment, items[0]) ? ' task-comment-list-continued' : ''}`}>
      {items.map((comment, index) => <CommentItem key={comment.id} boardId={boardId} taskId={taskId} comment={comment} isReply={isReply} continued={shouldStackComments(index === 0 ? previousComment : items[index - 1], comment)} />)}
    </ul>
  )
}

type CommentListProps = TaskScope & {
  parentId?: string
  cursor?: string
  previousComment?: TaskComment
  refreshRevision?: number
  postedComments?: TaskComment[]
  onPostsLoaded?: (ids: string[]) => void
}

function CommentList({
  boardId, taskId, parentId, cursor, previousComment,
  refreshRevision = 0, postedComments = [], onPostsLoaded,
}: CommentListProps) {
  const [showNext, setShowNext] = useState(false)
  const load = useCallback(() => getTaskComments(boardId, taskId, parentId, cursor), [boardId, taskId, parentId, cursor])
  const { data, error, isLoading, reload } = useRequestQuery({ load })
  const lastRefreshRevision = useRef(refreshRevision)
  useEffect(() => {
    if (lastRefreshRevision.current === refreshRevision) return
    lastRefreshRevision.current = refreshRevision
    void reload({ preserveData: true })
  }, [refreshRevision, reload])
  useEffect(() => {
    if (data && onPostsLoaded) onPostsLoaded(data.items.map(comment => comment.id))
  }, [data, onPostsLoaded])
  const loadedIds = new Set(data?.items.map(comment => comment.id))
  const remainingPosts = postedComments.filter(comment => !loadedIds.has(comment.id))
  if (isLoading && !data && !remainingPosts.length) return <p role="status">Loading comments...</p>
  let nextPage = null
  if (data?.nextCursor) {
    if (showNext) {
      nextPage = <CommentList key={data.nextCursor} boardId={boardId} taskId={taskId} parentId={parentId} cursor={data.nextCursor} previousComment={data.items.at(-1)} refreshRevision={refreshRevision} postedComments={remainingPosts} onPostsLoaded={onPostsLoaded} />
    } else {
      nextPage = <button type="button" className="secondary-button" onClick={() => setShowNext(true)}>Load more comments</button>
    }
  }
  return (
    <>
      {error ? <div role="alert">{error} <button type="button" onClick={() => void reload({ preserveData: true })}>Retry comments</button></div> : null}
      <CommentEntries boardId={boardId} taskId={taskId} items={data?.items ?? []} previousComment={previousComment} isReply={Boolean(parentId)} />
      {parentId && data?.items.length === 0 ? <p>No replies.</p> : null}
      {nextPage}
      {(!data?.nextCursor || !showNext) && remainingPosts.length > 0 ? (
        <>
          {data?.nextCursor ? <p>New comments</p> : null}
          <CommentEntries boardId={boardId} taskId={taskId} items={remainingPosts} previousComment={data?.nextCursor ? undefined : data?.items.at(-1) ?? previousComment} isReply={false} />
        </>
      ) : null}
    </>
  )
}

function TaskCommentsContent({ boardId, taskId, canComment, onPendingWorkChange }: TaskScope & { canComment: boolean; onPendingWorkChange?: CommentWorkChangeHandler }) {
  const [refreshRevision, setRefreshRevision] = useState(0)
  const [postedComments, setPostedComments] = useState<TaskComment[]>([])
  const handlePostsLoaded = useCallback((ids: string[]) => {
    setPostedComments(current => {
      if (!current.some(comment => ids.includes(comment.id))) return current
      return current.filter(comment => !ids.includes(comment.id))
    })
  }, [])
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), COMMENT_TIME_REFRESH_MS)
    return () => window.clearInterval(timer)
  }, [])
  return (
    <CommentClock.Provider value={now}>
    <section className="task-details-section" aria-label="Comments">
      <h3>Comments</h3>
      <CommentList boardId={boardId} taskId={taskId} refreshRevision={refreshRevision} postedComments={postedComments} onPostsLoaded={handlePostsLoaded} />
      <AddCommentForm boardId={boardId} taskId={taskId} canComment={canComment} onPendingWorkChange={onPendingWorkChange} onCreated={created => {
        setPostedComments(current => [...current, created])
        setRefreshRevision(current => current + 1)
      }} />
    </section>
    </CommentClock.Provider>
  )
}

export function TaskComments({ boardId, taskId, canComment = false, onPendingWorkChange }: TaskScope & { canComment?: boolean; onPendingWorkChange?: CommentWorkChangeHandler }) {
  return <TaskCommentsContent key={`${boardId}:${taskId}`} boardId={boardId} taskId={taskId} canComment={canComment} onPendingWorkChange={onPendingWorkChange} />
}
