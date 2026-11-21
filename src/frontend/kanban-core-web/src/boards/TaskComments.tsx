import { MarkdownRenderer } from '../components/MarkdownRenderer'
import { MarkdownEditor } from '../components/MarkdownEditor'
import { LoadingIndicator } from '../components/StateComponents'
import { createContext, useCallback, useContext, useEffect, useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { toReadableRequestError, useRequestQuery } from '../lib/requestState'
import { createTaskComment, deleteTaskComment, getTaskComment, updateTaskComment, getTaskCommentRevisions, getTaskComments, TASK_COMMENT_CONTENT_MAX_LENGTH, type TaskComment } from './taskCommentsApi'
import { getCommentAuthorName, getCommentTimeLabel, shouldStackComments } from './commentPresentation'
import { ApiError } from '../lib/api'
import { loadAuthSession } from '../auth/authStorage'
import { getSessionUserId } from '../auth/roles'

type TaskScope = { boardId: string; taskId: string }
type CommentPage = Awaited<ReturnType<typeof getTaskComments>>
type CommentSnapshot = Awaited<ReturnType<typeof getTaskComment>>

type ReplyPages = Map<string, Map<string | undefined, CommentPage>>
type CommentWorkChangeHandler = (hasPendingWork: boolean) => void
const CommentSyncRevision = createContext(0)
const CommentClock = createContext(0)
const CommentListVisibility = createContext(true)
type CommentActionContext = {
  canComment: boolean
  userId: string | null
  setPending: (id: string, pending: boolean) => void
  openEditor: (comment: TaskComment, deleting: boolean, target: HTMLElement | null) => void
  setEditorTarget: (commentId: string, target: HTMLElement | null) => void
  editingCommentId: string | null
  savedComments: Map<string, { supersededVersions: Set<number>; comment: TaskComment }>
  deletedComments: Set<string>
  refreshRevision: number
  openReply: (comment: TaskComment, target: HTMLElement | null) => void
  setReplyTarget: (commentId: string, target: HTMLElement | null) => void
  replyingCommentId: string | null
  postedReplies: Map<string, TaskComment[]>
  onRepliesLoaded: (parentId: string, ids: string[]) => void
  replyThreads: Map<string, boolean>
  setReplyThreadOpen: (commentId: string, isOpen: boolean) => void
  replyPages: ReplyPages
  rememberReplyPage: (commentId: string, cursor: string | undefined, page: CommentPage) => void
}
const CommentActions = createContext<CommentActionContext>({
  canComment: false, userId: null, setPending: () => {}, openEditor: () => {}, setEditorTarget: () => {}, editingCommentId: null, savedComments: new Map(), deletedComments: new Set(), refreshRevision: 0,
  openReply: () => {}, setReplyTarget: () => {}, replyingCommentId: null, postedReplies: new Map(), onRepliesLoaded: () => {},
  replyThreads: new Map(), setReplyThreadOpen: () => {},
  replyPages: new Map(), rememberReplyPage: () => {},
})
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
        <span><time dateTime={timestamp} title={fullDate}>{getCommentTimeLabel(timestamp, now)}</time>{edited ? ' (edited)' : ''}</span>
      </div>
      {children}
    </div>
  )
}

function AddCommentForm({ boardId, taskId, canComment, onCreated, onPendingWorkChange, parentComment, inlineTarget, onClose }: TaskScope & {
  canComment: boolean
  onCreated: (comment: TaskComment) => void
  onPendingWorkChange?: CommentWorkChangeHandler
  parentComment?: TaskComment
  inlineTarget?: HTMLElement | null
  onClose?: () => void
}) {
  const [content, setContent] = useState('')
  const [error, setError] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)
  const pending = useRef(false)
  const mounted = useRef(true)
  const formRef = useRef<HTMLFormElement>(null)
  useLayoutEffect(() => {
    if (parentComment) formRef.current?.querySelector('textarea')?.focus()
  }, [parentComment, inlineTarget])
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
      const created = parentComment
        ? await createTaskComment(boardId, taskId, trimmed, parentComment.id)
        : await createTaskComment(boardId, taskId, trimmed)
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

  if (!canComment && !content && !isSubmitting && !parentComment) return null

  const inputId = parentComment ? 'new-task-reply' : 'new-task-comment'
  const lengthId = `${inputId}-length`
  let submitLabel = parentComment ? 'Reply' : 'Comment'
  if (isSubmitting) submitLabel = 'Posting...'
  const form = (
    <form ref={formRef} className="task-comment-form" onSubmit={event => void submit(event)}>
      <div className="form-field">
        <label htmlFor={inputId}>{parentComment ? `Reply to ${getCommentAuthorName(parentComment.authorDisplayName, parentComment.authorUserName)}` : 'Add a comment'}</label>
        {parentComment && !inlineTarget ? <MarkdownRenderer value={parentComment.content} /> : null}
        <MarkdownEditor id={inputId} value={content} maxLength={TASK_COMMENT_CONTENT_MAX_LENGTH}
          placeholder={parentComment ? 'Write a reply...' : 'Write a comment...'} rows={4}
          disabled={isSubmitting || !canComment} onChange={event => {
            const nextContent = event.target.value
            setContent(nextContent)
            onPendingWorkChange?.(Boolean(nextContent.trim()) || pending.current)
          }} aria-describedby={lengthId} />
      </div>
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {!canComment ? <p role="alert">Commenting is unavailable. Your draft is preserved.</p> : null}
      <div className="task-comment-form-footer">
        <small id={lengthId}>{content.length} / {TASK_COMMENT_CONTENT_MAX_LENGTH}</small>
        {onClose ? <button type="button" className="secondary-button" disabled={isSubmitting} onClick={onClose}>Cancel</button> : null}
        <button type="submit" className="primary-action-button" disabled={isSubmitting || !canComment || !content.trim()}>{submitLabel}</button>
      </div>
    </form>
  )
  if (!parentComment) return form
  if (inlineTarget) return createPortal(form, inlineTarget)
  return <div className="task-comment-editor-recovery"><p role="status">This thread is no longer visible. Your reply draft is preserved.</p>{form}</div>
}

function CommentModal({ label, busy = false, onClose, children }: {
  label: string
  busy?: boolean
  onClose?: () => void
  children: ReactNode
}) {
  const dialogRef = useRef<HTMLElement>(null)
  useEffect(() => {
    const previousFocus = document.activeElement
    dialogRef.current?.focus()
    return () => {
      if (previousFocus instanceof HTMLElement && previousFocus.isConnected) previousFocus.focus()
    }
  }, [])
  useEffect(() => {
    if (busy) dialogRef.current?.focus()
  }, [busy])

  function handleKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      if (!busy) onClose?.()
      return
    }
    if (event.key !== 'Tab') return
    const controls = event.currentTarget.querySelectorAll<HTMLElement>(':is(button, textarea):not(:disabled)')
    const first = controls[0]
    const last = controls[controls.length - 1]
    if (!first) {
      event.preventDefault()
      event.currentTarget.focus()
      return
    }
    if (event.shiftKey) {
      if (document.activeElement === first || document.activeElement === event.currentTarget) {
        event.preventDefault()
        last.focus()
      }
    } else if (document.activeElement === last || document.activeElement === event.currentTarget) {
      event.preventDefault()
      first.focus()
    }
  }

  return <div className="modal-backdrop" onMouseDown={event => {
    if (event.target === event.currentTarget && !busy) onClose?.()
  }}>
    <section ref={dialogRef} tabIndex={-1} className="task-comment-modal" role="dialog" aria-modal="true" aria-label={label} onKeyDown={handleKeyDown}>
      {children}
    </section>
  </div>
}

function CommentHistory({ boardId, taskId, commentId, onClose }: TaskScope & { commentId: string; onClose: () => void }) {
  const load = useCallback(() => getTaskCommentRevisions(boardId, taskId, commentId), [boardId, taskId, commentId])
  const { data, error, isLoading, reload } = useRequestQuery({ load })
  let content
  if (isLoading) {
    content = <p><LoadingIndicator label="Loading revision history..." /></p>
  } else if (error) {
    content = <div role="alert">{error} <button type="button" onClick={() => void reload()}>Retry history</button></div>
  } else if (data?.length) {
    const newestFirst = [...data].sort((left, right) =>
      Date.parse(right.replacedAt) - Date.parse(left.replacedAt) || right.revisionNumber - left.revisionNumber)
    content = (
      <ul className="task-comment-history-list">{newestFirst.map(revision => (
        <li key={revision.id}>
          <CommentIdentity displayName={revision.editorDisplayName} userName={revision.editorUserName} timestamp={revision.replacedAt}>
            <MarkdownRenderer className="task-comment-content" value={revision.content} />
          </CommentIdentity>
        </li>
      ))}</ul>
    )
  } else {
    content = <p>No previous versions.</p>
  }
  return (
    <CommentModal label="Revision history" onClose={onClose}>
      <h3>Revision history</h3>
      <section aria-label="Previous comment versions">{content}</section>
      <div className="modal-actions"><button type="button" className="secondary-button" onClick={onClose}>Close</button></div>
    </CommentModal>
  )
}

function CommentEditor({ boardId, taskId, comment, deleting, inlineTarget, onSaved, onDeleted, onClose }: TaskScope & {
  comment: TaskComment
  deleting: boolean
  inlineTarget: HTMLElement | null
  onSaved: (comment: TaskComment, previousVersion: number) => void
  onDeleted: () => void
  onClose: () => void
}) {
  const [baseline, setBaseline] = useState(comment)
  const [content, setContent] = useState(comment.content)
  const [error, setError] = useState('')
  const [conflict, setConflict] = useState<'modified' | 'deleted' | null>(null)
  const [showConflict, setShowConflict] = useState(false)
  const [busy, setBusy] = useState(false)
  const pending = useRef(false)
  const formRef = useRef<HTMLFormElement>(null)
  const { setPending, canComment } = useContext(CommentActions)
  const syncRevision = useContext(CommentSyncRevision)
  // An editor may open while a previously received hint is still refreshing its page.
  const lastSyncRevision = useRef(0)
  const latestSyncRevision = useRef(syncRevision)
  useLayoutEffect(() => { latestSyncRevision.current = syncRevision }, [syncRevision])
  useEffect(() => {
    if (busy || pending.current || lastSyncRevision.current === syncRevision) return
    let active = true
    // Keep hints pending until their verification finishes outside a save/reload operation.
    void getTaskComment(boardId, taskId, comment.id).then(latest => {
      if (!active || pending.current || latestSyncRevision.current !== syncRevision) return
      lastSyncRevision.current = syncRevision
      if (latest.version === baseline.version) return
      setConflict('modified')
      setShowConflict(true)
    }).catch(requestError => {
      if (!active || pending.current || latestSyncRevision.current !== syncRevision) return
      lastSyncRevision.current = syncRevision
      if (requestError instanceof ApiError && requestError.status === 404) {
        setConflict('deleted')
        setShowConflict(true)
      } else {
        setError(toReadableRequestError(requestError))
      }
    })
    return () => { active = false }
  }, [syncRevision, boardId, taskId, comment.id, baseline.version, busy])
  useEffect(() => {
    if (deleting) return
    const previousFocus = document.activeElement
    return () => {
      if (previousFocus instanceof HTMLElement && previousFocus.isConnected) previousFocus.focus()
    }
  }, [deleting])
  useEffect(() => {
    if (!deleting) formRef.current?.querySelector('textarea')?.focus()
  }, [deleting, inlineTarget])
  useEffect(() => {
    if (busy && !deleting) formRef.current?.focus()
  }, [busy, deleting])
  useEffect(() => {
    setPending(comment.id, true)
    return () => setPending(comment.id, false)
  }, [comment.id, setPending])

  function handleFailure(requestError: unknown) {
    if (requestError instanceof ApiError && (requestError.status === 404 ||
      (requestError.status === 409 && requestError.message.startsWith('Comment was modified')))) {
      setConflict(requestError.status === 404 ? 'deleted' : 'modified')
      setShowConflict(true)
    } else {
      setError(toReadableRequestError(requestError))
    }
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current || conflict || !canComment) return
    pending.current = true
    setBusy(true)
    setError('')
    try {
      if (deleting) {
        await deleteTaskComment(boardId, taskId, comment.id, baseline.version)
        onDeleted()
      } else {
        const latest = await updateTaskComment(boardId, taskId, comment.id, content.trim(), baseline.version)
        onSaved({ ...baseline, ...latest }, baseline.version)
      }
    } catch (requestError) {
      handleFailure(requestError)
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  async function reload() {
    if (pending.current) return
    pending.current = true
    setBusy(true)
    setError('')
    try {
      const latest = await getTaskComment(boardId, taskId, comment.id)
      // A newer hint makes this response unsafe to use as the replacement draft.
      if (latestSyncRevision.current !== syncRevision) return
      lastSyncRevision.current = syncRevision
      setBaseline({ ...baseline, ...latest })
      setContent(latest.content)
      setConflict(null)
      setShowConflict(false)
    } catch (requestError) {
      handleFailure(requestError)
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  const form = <form ref={formRef} tabIndex={-1} className={deleting ? 'login-form task-comment-delete-form' : 'task-comment-form task-comment-inline-editor'} aria-label={deleting ? 'Delete comment' : 'Edit comment'} onSubmit={event => void save(event)} onKeyDown={event => {
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
    }
  }}>
      {deleting ? <>
        <div className="task-comment-delete-header">
          <h3>Delete comment</h3>
          <button type="button" className="task-comment-action" aria-label="Close delete confirmation" title="Close" disabled={busy} onClick={onClose}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" aria-hidden="true" focusable="false"><path d="m6 6 12 12M18 6 6 18" /></svg>
          </button>
        </div>
        <p className="task-comment-delete-prompt">Are you sure you want to delete this comment?</p>
        <div className="task-comment-delete-preview">
          <CommentIdentity displayName={baseline.authorDisplayName} userName={baseline.authorUserName} timestamp={baseline.createdAt} edited={baseline.isEdited}>
            <MarkdownRenderer className="task-comment-content" value={baseline.content} />
          </CommentIdentity>
        </div>
      </> : <div className="form-field">
        <MarkdownEditor aria-label="Comment content" value={content} rows={5} maxLength={TASK_COMMENT_CONTENT_MAX_LENGTH}
          disabled={busy} onChange={event => setContent(event.target.value)} />
      </div>}
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {conflict ? <div role="alert">
        <p>{conflict === 'deleted' ? 'This comment was deleted or is no longer available.' : 'This comment changed in another session.'} Your draft is preserved.</p>
        {showConflict ? <>
          <p>Reload retrieves the latest version and replaces this draft. Cancel keeps your draft without saving.</p>
          <div className="modal-actions">
            <button type="button" className="secondary-button" disabled={busy} onClick={() => void reload()}>Reload</button>
            <button type="button" className="cancel-button" disabled={busy} onClick={() => setShowConflict(false)}>Cancel</button>
          </div>
        </> : <button type="button" className="secondary-button" disabled={busy} onClick={() => setShowConflict(true)}>Review conflict</button>}
      </div> : null}
      {!canComment ? <p role="alert">Commenting is unavailable. Your draft is preserved.</p> : null}
      <div className={deleting ? 'modal-actions task-comment-delete-actions' : 'modal-actions'}>
        {!deleting ? <button type="submit" className="primary-action-button" disabled={busy || !canComment || Boolean(conflict) || !content.trim()}>Save</button> : null}
        <button type="button" className="cancel-button" disabled={busy} onClick={onClose}>{conflict ? 'Discard draft and close' : 'Cancel'}</button>
        {deleting ? <button type="submit" className="danger-button" disabled={busy || !canComment || Boolean(conflict)}>Delete</button> : null}
      </div>
    </form>

  if (deleting) return <CommentModal label="Delete comment" busy={busy}>{form}</CommentModal>
  if (inlineTarget) return createPortal(form, inlineTarget)
  return <div className="task-comment-editor-recovery"><p role="status">This comment is no longer in the visible list. Your draft is preserved.</p>{form}</div>
}

function CommentItem({ boardId, taskId, comment, isReply, continued }: TaskScope & { comment: TaskComment; isReply: boolean; continued: boolean }) {
  const actions = useContext(CommentActions)
  const isVisible = useContext(CommentListVisibility)
  const [historyOpen, setHistoryOpen] = useState(false)
  const repliesOpen = actions.replyThreads.get(comment.id) === true
  const repliesRequested = actions.replyThreads.has(comment.id)
  const [repliesLoaded, setRepliesLoaded] = useState(() => actions.replyPages.get(comment.id)?.has(undefined) === true)
  const [replyRefreshRevision, setReplyRefreshRevision] = useState(0)
  const handleReplyPageLoad = useCallback(() => setRepliesLoaded(true), [])
  const isReplying = actions.replyingCommentId === comment.id
  const hasPostedReplies = Boolean(actions.postedReplies.get(comment.id)?.length)
  const showReplies = repliesOpen && (repliesLoaded || hasPostedReplies)
  function expandReplies() {
    if (repliesLoaded && !repliesOpen) setReplyRefreshRevision(current => current + 1)
    actions.setReplyThreadOpen(comment.id, true)
  }
  const canManageComment = actions.canComment && actions.userId === comment.authorUserId
  const canReply = !isReply && actions.canComment
  const isEditing = actions.editingCommentId === comment.id
  const hasCommentActions = !isEditing && (canReply || canManageComment || comment.isEdited)
  const contentTarget = useRef<HTMLDivElement | null>(null)
  const replyTarget = useRef<HTMLDivElement | null>(null)
  const { setEditorTarget, setReplyTarget, onRepliesLoaded } = actions
  const registerReplyTarget = useCallback((target: HTMLDivElement | null) => {
    replyTarget.current = target
    setReplyTarget(comment.id, target)
  }, [comment.id, setReplyTarget])
  const handleRepliesLoaded = useCallback((ids: string[]) => onRepliesLoaded(comment.id, ids), [comment.id, onRepliesLoaded])
  const registerContentTarget = useCallback((target: HTMLDivElement | null) => {
    contentTarget.current = target
    setEditorTarget(comment.id, isVisible ? target : null)
  }, [comment.id, isVisible, setEditorTarget])
  const commentContent = <div className="task-comment-content" ref={registerContentTarget} title={continued ? new Date(comment.createdAt).toLocaleString(undefined, { dateStyle: 'full', timeStyle: 'long' }) : undefined}>
    {!isEditing ? <><MarkdownRenderer value={comment.content} />{continued && comment.isEdited ? <small className="task-comment-edited"> (edited)</small> : null}</> : null}
  </div>
  let repliesLabel = 'View replies'
  if (showReplies) repliesLabel = 'Hide replies'
  else if (comment.replyCount > 0) repliesLabel = `View ${comment.replyCount} ${comment.replyCount === 1 ? 'reply' : 'replies'}`
  if (actions.deletedComments.has(comment.id)) return null
  return (
    <li className={continued ? 'task-comment-continued' : undefined}>
      <div className={`task-comment-body${hasCommentActions ? ' task-comment-body-with-actions' : ''}`}>
        {continued ? (
          <div className="task-comment-continuation" aria-label={getCommentAuthorName(comment.authorDisplayName, comment.authorUserName)}>
            {commentContent}
          </div>
        ) : <CommentIdentity displayName={comment.authorDisplayName} userName={comment.authorUserName} timestamp={comment.createdAt} edited={comment.isEdited}>
          {commentContent}
        </CommentIdentity>}
        {hasCommentActions ? <div className="task-comment-actions">
          {canReply ? <button type="button" className="task-comment-action" aria-label="Reply to comment" title="Reply to comment" onClick={() => {
            expandReplies()
            actions.openReply(comment, replyTarget.current)
          }}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
              <path d="m9 10-5 5 5 5M4 15h11a5 5 0 0 0 0-10h-3" />
            </svg>
          </button> : null}
          {canManageComment ? <>
            <button type="button" className="task-comment-action" aria-label="Edit comment" title="Edit comment" onClick={() => actions.openEditor(comment, false, contentTarget.current)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
                <path d="m16 3 5 5M4 20l4-1L21 6a2.1 2.1 0 0 0-3-3L5 16l-1 4Z" />
              </svg>
            </button>
            <button type="button" className="task-comment-action task-comment-action-delete" aria-label="Delete comment" title="Delete comment" onClick={() => actions.openEditor(comment, true, contentTarget.current)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
                <path d="M3 6h18M9 6V3h6v3M5 6l1 15h12l1-15M10 10v7M14 10v7" />
              </svg>
            </button>
          </> : null}
          {comment.isEdited ? <button type="button" className="task-comment-action" aria-label={historyOpen ? 'Hide history' : 'View history'} title={historyOpen ? 'Hide history' : 'View history'} aria-expanded={historyOpen} onClick={() => setHistoryOpen(!historyOpen)}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
              <path d="M3 11a9 9 0 1 1 2.7 7.4M3 4v7h7M12 7v5l3 2" />
            </svg>
          </button> : null}
        </div> : null}
      </div>
      {historyOpen ? <CommentHistory key={comment.version} boardId={boardId} taskId={taskId} commentId={comment.id} onClose={() => setHistoryOpen(false)} /> : null}
      {!isReply && (comment.replyCount > 0 || actions.postedReplies.has(comment.id) || repliesRequested || isReplying) ? (
        <>
          <button type="button" className="task-comment-thread-toggle" aria-expanded={showReplies || isReplying}
            aria-busy={repliesRequested && !repliesLoaded} onClick={() => {
              if (repliesOpen) actions.setReplyThreadOpen(comment.id, false)
              else expandReplies()
            }}>
            <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false"><path d="m4 6 4 4 4-4" /></svg>
            {repliesLabel}
            <span className="task-comment-thread-progress" aria-hidden="true" />
          </button>
          {repliesRequested || isReplying ? <section className="task-comment-thread" hidden={!showReplies && !isReplying} aria-label={`Replies to ${getCommentAuthorName(comment.authorDisplayName, comment.authorUserName)}`}>
            <div hidden={!showReplies}>
              <CommentListVisibility.Provider value={showReplies}>
                <CommentList boardId={boardId} taskId={taskId} parentId={comment.id} refreshRevision={actions.refreshRevision + replyRefreshRevision}
                  refreshEnabled={repliesOpen} postedComments={actions.postedReplies.get(comment.id)} onPostsLoaded={handleRepliesLoaded} onInitialLoad={handleReplyPageLoad} />
              </CommentListVisibility.Provider>
            </div>
            <div ref={registerReplyTarget} />
          </section> : null}
        </>
      ) : null}
    </li>
  )
}

function applySavedContent(comment: TaskComment, saved: TaskComment) {
  // Reply metadata may have changed without advancing the comment's concurrency token.
  return {
    ...comment,
    content: saved.content,
    version: saved.version,
    updatedAt: saved.updatedAt,
    isEdited: saved.isEdited,
  }
}

function CommentEntries({ boardId, taskId, items, previousComment, isReply }: TaskScope & {
  items: TaskComment[]
  previousComment?: TaskComment
  isReply: boolean
}) {
  const { savedComments } = useContext(CommentActions)
  function getDisplayedComment(comment: TaskComment) {
    const saved = savedComments.get(comment.id)
    if (!saved?.supersededVersions.has(comment.version)) return comment
    return applySavedContent(comment, saved.comment)
  }
  if (!items.length) return null
  const displayedItems = items.map(getDisplayedComment)
  const displayedPrevious = previousComment ? getDisplayedComment(previousComment) : undefined
  return (
    <ul className={`task-comment-list${shouldStackComments(displayedPrevious, displayedItems[0]) ? ' task-comment-list-continued' : ''}`}>
      {displayedItems.map((comment, index) => <CommentItem key={comment.id} boardId={boardId} taskId={taskId} comment={comment} isReply={isReply} continued={shouldStackComments(index === 0 ? displayedPrevious : displayedItems[index - 1], comment)} />)}
    </ul>
  )
}

type CommentListProps = TaskScope & {
  parentId?: string
  cursor?: string
  previousComment?: TaskComment
  refreshRevision?: number
  refreshEnabled?: boolean
  postedComments?: TaskComment[]
  onPostsLoaded?: (ids: string[]) => void
  onInitialLoad?: (error: string | null) => void
  precedingCommentIds?: ReadonlySet<string>
}

function CommentList({
  boardId, taskId, parentId, cursor, previousComment,
  refreshRevision = 0, refreshEnabled = true, postedComments = [], onPostsLoaded, onInitialLoad, precedingCommentIds,
}: CommentListProps) {
  const { replyPages, rememberReplyPage } = useContext(CommentActions)
  const cachedReplyPages = parentId ? replyPages.get(parentId) : undefined
  const cachedPage = cachedReplyPages?.get(cursor)
  const [nextPageStatus, setNextPageStatus] = useState<'idle' | 'loading' | 'loaded'>(() =>
    cachedPage?.nextCursor && cachedReplyPages?.has(cachedPage.nextCursor) ? 'loaded' : 'idle')
  const [nextPageError, setNextPageError] = useState('')
  const handleNextPageLoad = useCallback((error: string | null) => {
    setNextPageError(error || '')
    setNextPageStatus(error ? 'idle' : 'loaded')
  }, [])
  const load = useCallback(() => getTaskComments(boardId, taskId, parentId, cursor), [boardId, taskId, parentId, cursor])
  const [error, setError] = useState('')
  const handleLoadError = useCallback((requestError: unknown) => setError(toReadableRequestError(requestError)), [])
  const handleLoadSuccess = useCallback((page: CommentPage) => {
    setError('')
    if (parentId) rememberReplyPage(parentId, cursor, page)
  }, [parentId, cursor, rememberReplyPage])
  const { data, isLoading, reload } = useRequestQuery({ load, initialData: cachedPage, onError: handleLoadError, onSuccess: handleLoadSuccess })
  const initialLoadReported = useRef(Boolean(cachedPage))
  useLayoutEffect(() => {
    if (!onInitialLoad || isLoading || initialLoadReported.current) return
    initialLoadReported.current = true
    // Reveal the loaded page before paint, without swapping the button for a loading message.
    onInitialLoad(error || null)
  }, [error, isLoading, onInitialLoad])
  const lastRefreshRevision = useRef(refreshRevision)
  useEffect(() => {
    if (!refreshEnabled || lastRefreshRevision.current === refreshRevision) return
    lastRefreshRevision.current = refreshRevision
    void reload({ preserveData: true })
  }, [refreshEnabled, refreshRevision, reload])
  useEffect(() => {
    if (data && onPostsLoaded) onPostsLoaded(data.items.map(comment => comment.id))
  }, [data, onPostsLoaded])
  const items = data?.items.filter(comment => !precedingCommentIds?.has(comment.id)) ?? []
  const loadedIds = new Set(precedingCommentIds)
  for (const comment of data?.items ?? []) loadedIds.add(comment.id)
  const remainingPosts = postedComments.filter(comment => !loadedIds.has(comment.id))
  if (isLoading && !data && !remainingPosts.length && !error) {
    return onInitialLoad ? null : <p><LoadingIndicator label="Loading comments..." /></p>
  }
  let nextPage = null
  if (data?.nextCursor) {
    nextPage = <>
      {nextPageStatus !== 'loaded' ? <div className="task-comment-pagination">
        <button type="button" className="secondary-button task-comment-load-more"
          aria-disabled={nextPageStatus === 'loading'} aria-busy={nextPageStatus === 'loading'}
          onClick={() => {
            if (nextPageStatus === 'loading') return
            setNextPageError('')
            setNextPageStatus('loading')
          }}>{parentId ? 'Load more replies' : 'Load more comments'}</button>
        {nextPageError ? <p className="form-error" role="alert">{nextPageError}</p> : null}
      </div> : null}
      {nextPageStatus !== 'idle' ? <div hidden={nextPageStatus !== 'loaded'}>
        {/* Keep loaded pages mounted when refreshed cursors shift; hide overlaps until each page catches up. */}
        <CommentList boardId={boardId} taskId={taskId} parentId={parentId} cursor={data.nextCursor} previousComment={data.items.at(-1)} refreshRevision={refreshRevision} refreshEnabled={refreshEnabled} postedComments={nextPageStatus === 'loaded' ? remainingPosts : []} onPostsLoaded={onPostsLoaded} onInitialLoad={handleNextPageLoad} precedingCommentIds={loadedIds} />
      </div> : null}
    </>
  }
  return (
    <>
      {error ? <div role="alert">{error} <button type="button" aria-busy={isLoading} aria-disabled={isLoading}
        onClick={() => { if (!isLoading) void reload({ preserveData: true }) }}>Retry comments</button></div> : null}
      <CommentEntries boardId={boardId} taskId={taskId} items={items} previousComment={previousComment} isReply={Boolean(parentId)} />
      {!parentId && data?.items.length === 0 && !remainingPosts.length && !error ? <p>No comments yet.</p> : null}
      {nextPage}
      {(!data?.nextCursor || nextPageStatus !== 'loaded') && remainingPosts.length > 0 ? (
        <CommentEntries boardId={boardId} taskId={taskId} items={remainingPosts} previousComment={data?.nextCursor ? undefined : data?.items.at(-1) ?? previousComment} isReply={Boolean(parentId)} />
      ) : null}
    </>
  )
}

function reconcilePostedComment(items: TaskComment[], original: TaskComment, latest: CommentSnapshot | null) {
  if (!latest) {
    return items.filter(item => item.id !== original.id || item.version !== original.version)
  }
  return items.map(item => {
    // A local save may have advanced this retained comment while the read was pending.
    if (item.id !== original.id || item.version !== original.version) return item
    return { ...item, ...latest }
  })
}

function TaskCommentsContent({ boardId, taskId, canComment, onPendingWorkChange, syncRevision }: TaskScope & { canComment: boolean; onPendingWorkChange?: CommentWorkChangeHandler; syncRevision: number }) {
  // Keep draft state outside paged lists; only the inline form is placed in its comment row.
  const [editor, setEditor] = useState<{ comment: TaskComment; deleting: boolean; inlineTarget: HTMLElement | null } | null>(null)
  const setEditorTarget = useCallback((commentId: string, target: HTMLElement | null) => {
    setEditor(current => {
      if (!current || current.comment.id !== commentId || current.inlineTarget === target) return current
      return { ...current, inlineTarget: target }
    })
  }, [])
  const [savedComments, setSavedComments] = useState<CommentActionContext['savedComments']>(new Map())
  const [deletedComments, setDeletedComments] = useState(new Set<string>())
  const pendingWork = useRef(new Set<string>())
  useEffect(() => {
    function warnBeforeLeaving(event: BeforeUnloadEvent) {
      if (pendingWork.current.size === 0) return
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', warnBeforeLeaving)
    return () => window.removeEventListener('beforeunload', warnBeforeLeaving)
  }, [])
  const setPending = useCallback((id: string, pending: boolean) => {
    if (pending) pendingWork.current.add(id)
    else pendingWork.current.delete(id)
    onPendingWorkChange?.(pendingWork.current.size > 0)
  }, [onPendingWorkChange])
  const setNewCommentPending = useCallback((pending: boolean) => setPending('new', pending), [setPending])
  const setReplyPending = useCallback((pending: boolean) => setPending('reply', pending), [setPending])
  const [replyingTo, setReplyingTo] = useState<{ comment: TaskComment; inlineTarget: HTMLElement | null } | null>(null)
  const setReplyTarget = useCallback((commentId: string, target: HTMLElement | null) => {
    setReplyingTo(current => {
      if (!current || current.comment.id !== commentId || current.inlineTarget === target) return current
      return { ...current, inlineTarget: target }
    })
  }, [])
  const [postedReplies, setPostedReplies] = useState(new Map<string, TaskComment[]>())
  // Keep confirmed reply pages when their parent row moves between pending posts and server pages.
  const [replyPages, setReplyPages] = useState<ReplyPages>(new Map())
  const rememberReplyPage = useCallback((commentId: string, cursor: string | undefined, page: CommentPage) => {
    setReplyPages(current => {
      const threadPages = current.get(commentId)
      if (threadPages?.get(cursor) === page) return current
      return new Map(current).set(commentId, new Map(threadPages).set(cursor, page))
    })
  }, [])
  // Rows can move between pending posts and server pages without changing the user's thread choice.
  const [replyThreads, setReplyThreads] = useState(new Map<string, boolean>())
  const setReplyThreadOpen = useCallback((commentId: string, isOpen: boolean) => {
    setReplyThreads(current => {
      if (current.has(commentId) && current.get(commentId) === isOpen) return current
      return new Map(current).set(commentId, isOpen)
    })
  }, [])
  const handleRepliesLoaded = useCallback((parentId: string, ids: string[]) => {
    setPostedReplies(current => {
      const pendingReplies = current.get(parentId)
      if (!pendingReplies?.some(reply => ids.includes(reply.id))) return current
      return new Map(current).set(parentId, pendingReplies.filter(reply => !ids.includes(reply.id)))
    })
  }, [])
  const [refreshRevision, setRefreshRevision] = useState(0)
  const [postedComments, setPostedComments] = useState<TaskComment[]>([])
  const handlePostsLoaded = useCallback((ids: string[]) => {
    setPostedComments(current => {
      if (!current.some(comment => ids.includes(comment.id))) return current
      return current.filter(comment => !ids.includes(comment.id))
    })
  }, [])
  const [postSyncError, setPostSyncError] = useState('')
  const [postSyncLoading, setPostSyncLoading] = useState(false)
  const [postSyncRetry, setPostSyncRetry] = useState(0)
  const retainedPosts = useRef({ postedComments, postedReplies, syncRevision, refreshRevision })
  useLayoutEffect(() => {
    retainedPosts.current = { postedComments, postedReplies, syncRevision, refreshRevision }
  }, [postedComments, postedReplies, syncRevision, refreshRevision])
  const initialSyncRevision = useRef(syncRevision)
  // Local create/save responses can change targets while a hint's read is pending.
  // Snapshot updates do not advance refreshRevision, so reconciliation cannot loop.
  useEffect(() => {
    if (syncRevision === initialSyncRevision.current && postSyncRetry === 0) return
    const targets: { comment: TaskComment; parentId?: string }[] = retainedPosts.current.postedComments
      .map(comment => ({ comment }))
    for (const [parentId, replies] of retainedPosts.current.postedReplies) {
      for (const comment of replies) targets.push({ comment, parentId })
    }
    let active = true
    setPostSyncLoading(true)

    async function refreshPost(comment: TaskComment, parentId: string | undefined) {
      let latest: CommentSnapshot | null
      try {
        latest = await getTaskComment(boardId, taskId, comment.id)
      } catch (requestError) {
        if (!(requestError instanceof ApiError) || requestError.status !== 404) {
          return toReadableRequestError(requestError)
        }
        latest = null
      }
      if (!active || retainedPosts.current.syncRevision !== syncRevision
        || retainedPosts.current.refreshRevision !== refreshRevision) return ''
      if (!latest) setDeletedComments(current => new Set(current).add(comment.id))
      if (parentId) {
        setPostedReplies(current => {
          const replies = current.get(parentId)
          if (!replies) return current
          return new Map(current).set(parentId, reconcilePostedComment(replies, comment, latest))
        })
      } else {
        setPostedComments(current => reconcilePostedComment(current, comment, latest))
      }
      return ''
    }

    void Promise.all(targets.map(({ comment, parentId }) => refreshPost(comment, parentId))).then(errors => {
      if (!active || retainedPosts.current.syncRevision !== syncRevision
        || retainedPosts.current.refreshRevision !== refreshRevision) return
      setPostSyncError(errors.find(Boolean) || '')
      setPostSyncLoading(false)
    })
    return () => { active = false }
  }, [boardId, taskId, syncRevision, refreshRevision, postSyncRetry])
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), COMMENT_TIME_REFRESH_MS)
    return () => window.clearInterval(timer)
  }, [])
  return (
    <CommentSyncRevision.Provider value={syncRevision}>
    <CommentClock.Provider value={now}>
    <CommentActions.Provider value={{ canComment, userId: getSessionUserId(loadAuthSession()), setPending,
      openEditor: (comment, deleting, inlineTarget) => setEditor(current => {
        if (current) return current
        return { comment, deleting, inlineTarget }
      }), setEditorTarget, editingCommentId: editor && !editor.deleting ? editor.comment.id : null, savedComments, deletedComments, refreshRevision: refreshRevision + syncRevision,
      openReply: (comment, inlineTarget) => setReplyingTo(current => current || { comment, inlineTarget }), setReplyTarget,
      replyingCommentId: replyingTo?.comment.id || null, postedReplies, onRepliesLoaded: handleRepliesLoaded, replyThreads, setReplyThreadOpen,
      replyPages, rememberReplyPage }}>
    <section className="task-details-section" aria-label="Comments">
      <h3>Comments</h3>
      {postSyncError ? <div role="alert">{postSyncError} <button type="button" aria-busy={postSyncLoading} aria-disabled={postSyncLoading}
        onClick={() => { if (!postSyncLoading) setPostSyncRetry(current => current + 1) }}>Retry comment synchronization</button></div> : null}
      <CommentList boardId={boardId} taskId={taskId} refreshRevision={refreshRevision + syncRevision} postedComments={postedComments} onPostsLoaded={handlePostsLoaded} />
      {replyingTo ? <AddCommentForm key={replyingTo.comment.id} boardId={boardId} taskId={taskId} canComment={canComment && !deletedComments.has(replyingTo.comment.id)}
        parentComment={replyingTo.comment} inlineTarget={replyingTo.inlineTarget} onPendingWorkChange={setReplyPending} onClose={() => setReplyingTo(null)} onCreated={created => {
          setPostedReplies(current => new Map(current).set(replyingTo.comment.id, [...(current.get(replyingTo.comment.id) || []), created]))
          setRefreshRevision(current => current + 1)
          setReplyingTo(null)
        }} /> : null}
      <AddCommentForm boardId={boardId} taskId={taskId} canComment={canComment} onPendingWorkChange={setNewCommentPending} onCreated={created => {
        setPostedComments(current => [...current, created])
        setRefreshRevision(current => current + 1)
      }} />
      {editor ? <CommentEditor key={editor.comment.id} boardId={boardId} taskId={taskId} comment={editor.comment} deleting={editor.deleting} inlineTarget={editor.inlineTarget}
        onSaved={(latest, previousVersion) => {
          // A newer REST snapshot can arrive before this save's response.
          setPostedComments(current => current.map(item => {
            if (item.id !== latest.id || item.version !== previousVersion) return item
            return applySavedContent(item, latest)
          }))
          setPostedReplies(current => {
            const next = new Map(current)
            for (const [parentId, replies] of current) {
              next.set(parentId, replies.map(item => {
                if (item.id !== latest.id || item.version !== previousVersion) return item
                return applySavedContent(item, latest)
              }))
            }
            return next
          })
          setSavedComments(current => {
            // Failed page refreshes may still show any version replaced by local edits.
            const supersededVersions = new Set(current.get(latest.id)?.supersededVersions)
            supersededVersions.add(editor.comment.version)
            supersededVersions.add(previousVersion)
            return new Map(current).set(latest.id, { supersededVersions, comment: latest })
          })
          setRefreshRevision(current => current + 1)
          setEditor(null)
        }}
        onDeleted={() => {
          setDeletedComments(current => new Set(current).add(editor.comment.id))
          setRefreshRevision(current => current + 1)
          setEditor(null)
        }} onClose={() => setEditor(null)} /> : null}
    </section>
    </CommentActions.Provider>
    </CommentClock.Provider>
    </CommentSyncRevision.Provider>
  )
}

export function TaskComments({ boardId, taskId, canComment = false, onPendingWorkChange, syncRevision = 0 }: TaskScope & { canComment?: boolean; onPendingWorkChange?: CommentWorkChangeHandler; syncRevision?: number }) {
  return <TaskCommentsContent key={`${boardId}:${taskId}`} boardId={boardId} taskId={taskId} canComment={canComment} onPendingWorkChange={onPendingWorkChange} syncRevision={syncRevision} />
}
