import { apiClient } from '../lib/api'

export type TaskComment = {
  id: string
  authorUserId: string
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
  revisionNumber: number
  replacedAt: string
}

type CommentPage = { items: TaskComment[]; nextCursor: string | null }

export function getTaskComments(boardId: string, taskId: string, parentId?: string, cursor?: string) {
  const path = `/boards/${boardId}/tasks/${taskId}/comments${parentId ? `/${parentId}/replies` : ''}`
  return apiClient.get<CommentPage>(`${path}${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`)
}

export function getTaskCommentRevisions(boardId: string, taskId: string, commentId: string) {
  return apiClient.get<TaskCommentRevision[]>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}/revisions`)
}
