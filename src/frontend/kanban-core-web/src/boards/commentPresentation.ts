import type { TaskComment } from './taskCommentsApi'

const COMMENT_STACK_WINDOW_MS = 60_000
const relativeTime = new Intl.RelativeTimeFormat('en', { numeric: 'auto' })
const timeUnits: [Intl.RelativeTimeFormatUnit, number][] = [
  ['year', 365 * 24 * 60 * 60],
  ['month', 30 * 24 * 60 * 60],
  ['week', 7 * 24 * 60 * 60],
  ['day', 24 * 60 * 60],
  ['hour', 60 * 60],
  ['minute', 60],
]

export function getCommentAuthorName(displayName?: string | null, userName?: string | null) {
  return displayName?.trim() || userName?.trim() || 'Unknown user'
}

export function shouldStackComments(previous: TaskComment | undefined, current: TaskComment) {
  if (!previous || previous.authorUserId !== current.authorUserId) return false
  if (previous.isEdited || current.isEdited) return false
  const gap = Date.parse(current.createdAt) - Date.parse(previous.createdAt)
  return gap >= 0 && gap < COMMENT_STACK_WINDOW_MS
}

export function getCommentTimeLabel(timestamp: string, now: number) {
  const seconds = Math.max(0, (now - new Date(timestamp).getTime()) / 1000)
  for (const [unit, duration] of timeUnits) {
    if (seconds >= duration) return relativeTime.format(-Math.floor(seconds / duration), unit)
  }
  return 'just now'
}
