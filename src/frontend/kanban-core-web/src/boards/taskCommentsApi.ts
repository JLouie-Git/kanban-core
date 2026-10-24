import { apiClient } from '../lib/api'

export type TaskComment = {
  id: string
  version: number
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

export function createTaskComment(boardId: string, taskId: string, content: string, parentCommentId: string | null = null) {
  return apiClient.post<TaskComment>(`/boards/${boardId}/tasks/${taskId}/comments`, { content, parentCommentId })
}

export function getTaskComments(boardId: string, taskId: string, parentId?: string, cursor?: string) {
  const path = `/boards/${boardId}/tasks/${taskId}/comments${parentId ? `/${parentId}/replies` : ''}`
  return apiClient.get<CommentPage>(`${path}${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`)
}

export function getTaskCommentRevisions(boardId: string, taskId: string, commentId: string) {
  return apiClient.get<TaskCommentRevision[]>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}/revisions`)
}

export function getTaskComment(boardId: string, taskId: string, commentId: string) {
  return apiClient.get<Pick<TaskComment, 'id' | 'content' | 'version' | 'updatedAt' | 'isEdited' | 'replyCount'>>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}`)
}

export function updateTaskComment(boardId: string, taskId: string, commentId: string, content: string, version: number) {
  return apiClient.put<Pick<TaskComment, 'id' | 'content' | 'version' | 'updatedAt' | 'isEdited'>>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}`, { content, version })
}

export function deleteTaskComment(boardId: string, taskId: string, commentId: string, version: number) {
  return apiClient.delete<void>(`/boards/${boardId}/tasks/${taskId}/comments/${commentId}?version=${version}`)
}
