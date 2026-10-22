import { apiClient } from '../lib/api'

export type TaskComment = {
  id: string
  authorUserId: string
  authorDisplayName?: string | null
  authorUserName?: string | null
  content: string
  createdAt: string
  updatedAt: string
  isEdited: boolean
  replyCount: number
}

export type TaskCommentRevision = {
  id: string
  commentId: string
  content: string
  editorUserId: string
  editorDisplayName?: string | null
  editorUserName?: string | null
  revisionNumber: number
  replacedAt: string
}

type CommentPage = { items: TaskComment[]; nextCursor: string | null }

export const TASK_COMMENT_CONTENT_MAX_LENGTH = 4000

export function createTaskComment(boardId: string, taskId: string, content: string) {
  return apiClient.post<TaskComment>(`/boards/${boardId}/tasks/${taskId}/comments`, { content, parentCommentId: null })
}

export function getTaskComments(boardId: string, taskId: string, parentId?: string, cursor?: string) {
  const path = `/boards/${boardId}/tasks/${taskId}/comments${parentId ? `/${parentId}/replies` : ''}`
  return apiClient.get<CommentPage>(`${path}${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`)
}

export function getTaskCommentRevisions(boardId: string, taskId: string, commentId: string) {
  return apiClient.get<TaskCommentRevision[]>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}/revisions`)
}
