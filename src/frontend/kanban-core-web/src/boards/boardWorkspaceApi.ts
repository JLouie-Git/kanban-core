import { apiClient } from '../lib/api'
import type { StatusOutcome } from './statusOutcomes'

export type BoardWorkspaceSummary = {
  id: string
  projectId: string
  name: string
  isActive: boolean
  isOwner: boolean
  isActiveMember: boolean
  isProjectActive: boolean
  status: string
  finishedAt?: string | null
}

export type BoardColumn = {
  id: string
  boardId: string
  name: string
  order: number
  version: number
  isActive: boolean
}

export type BoardStatus = {
  order: number
  outcome: StatusOutcome
  id: string
  boardId: string
  name: string
  version: number
  isActive: boolean
}

export type BoardTask = {
  outcome: StatusOutcome
  finishedAt: string | null
  id: string
  boardId: string
  columnId: string
  statusId: string
  title: string
  assigneeUserId: string | null
  assigneeDisplayName: string | null
  assigneeUserName: string | null
  order: number
  dueDate: string
  version: number
  isActive: boolean
}

export type BoardTaskDetails = BoardTask & {
  description: string | null
  createdAt: string
  updatedAt: string
}

export type BoardColumnWithTasks = BoardColumn & {
  tasks: BoardTask[]
}

export type BoardWorkspace = {
  board: BoardWorkspaceSummary
  columns: BoardColumnWithTasks[]
  statuses: BoardStatus[]
}

export type CreateColumnRequest = {
  name: string
}

export type CreateColumnResponse = BoardColumn

export type CreateStatusRequest = {
  outcome: StatusOutcome
  name: string
}

export type CreateStatusResponse = BoardStatus

export type UpdateColumnRequest = {
  name: string
  version: number
}

export type UpdateStatusRequest = {
  outcome?: StatusOutcome | null
  name: string
  version: number
}

export type ReorderColumnRequest = {
  order: number
  version: number
}

export type CreateTaskRequest = {
  columnId: string
  title: string | null
  description: string | null
  assigneeUserId: string | null
  order: number
  statusId: string
  dueDate: string | null
}

export type CreateTaskResponse = BoardTaskDetails

export type UpdateTaskRequest = {
  title: string | null
  description: string | null
  assigneeUserId: string | null
  statusId: string
  dueDate: string | null
  version: number
}

export type MoveTaskRequest = {
  targetColumnId: string
  order: number
  version: number
}

export async function getBoardWorkspaceSummary(projectId: string, boardId: string) {
  return apiClient.get<BoardWorkspaceSummary>(`/projects/${projectId}/boards/${boardId}/workspace-summary`)
}

export async function getBoardColumns(boardId: string) {
  return apiClient.get<BoardColumn[]>(`/boards/${boardId}/columns`)
}

export async function getBoardColumnsWithTasks(boardId: string): Promise<BoardColumnWithTasks[]> {
  const columns = await getBoardColumns(boardId)
  const taskGroups = await Promise.all(
    columns.map(column => getBoardTasks(boardId, column.id)),
  )

  return columns.map((column, index) => ({
    ...column,
    tasks: taskGroups[index] ?? [],
  }))
}

export async function createBoardColumn(boardId: string, request: CreateColumnRequest) {
  return apiClient.post<CreateColumnResponse>(`/boards/${boardId}/columns`, request)
}

export async function updateBoardColumn(boardId: string, columnId: string, request: UpdateColumnRequest) {
  return apiClient.put<void>(`/boards/${boardId}/columns/${columnId}`, request)
}

export async function reorderBoardColumn(boardId: string, columnId: string, request: ReorderColumnRequest) {
  return apiClient.patch<void>(`/boards/${boardId}/columns/${columnId}/order`, request)
}

export async function deleteBoardColumn(boardId: string, columnId: string, version: number) {
  return apiClient.delete<void>(`/boards/${boardId}/columns/${columnId}?version=${version}`)
}

export async function updateBoardColumnActiveState(boardId: string, columnId: string, isActive: boolean, version: number) {
  return apiClient.patch<void>(`/boards/${boardId}/columns/${columnId}/active-state`, { isActive, version })
}

export async function getBoardStatuses(boardId: string) {
  return apiClient.get<BoardStatus[]>(`/boards/${boardId}/statuses`)
}

export async function createBoardStatus(boardId: string, request: CreateStatusRequest) {
  return apiClient.post<CreateStatusResponse>(`/boards/${boardId}/statuses`, request)
}

export async function updateBoardStatus(boardId: string, statusId: string, request: UpdateStatusRequest) {
  return apiClient.put<void>(`/boards/${boardId}/statuses/${statusId}`, request)
}

export async function reorderBoardStatus(boardId: string, statusId: string, request: { order: number; version: number }) {
  return apiClient.patch<void>(`/boards/${boardId}/statuses/${statusId}/order`, request)
}

export async function deleteBoardStatus(boardId: string, statusId: string, version: number) {
  return apiClient.delete<void>(`/boards/${boardId}/statuses/${statusId}?version=${version}`)
}

export async function updateBoardStatusActiveState(boardId: string, statusId: string, isActive: boolean, version: number) {
  return apiClient.patch<void>(`/boards/${boardId}/statuses/${statusId}/active-state`, { isActive, version })
}

export async function getBoardTasks(boardId: string, columnId: string) {
  const searchParams = new URLSearchParams({
    columnId,
  })

  return apiClient.get<BoardTask[]>(`/boards/${boardId}/tasks?${searchParams}`)
}

export async function getBoardTask(boardId: string, taskId: string) {
  return apiClient.get<BoardTaskDetails>(`/boards/${boardId}/tasks/${encodeURIComponent(taskId)}`)
}

export async function createBoardTask(boardId: string, request: CreateTaskRequest) {
  return apiClient.post<CreateTaskResponse>(`/boards/${boardId}/tasks`, request)
}

export async function updateBoardTask(boardId: string, taskId: string, request: UpdateTaskRequest) {
  return apiClient.put<void>(`/boards/${boardId}/tasks/${taskId}`, request)
}

export async function moveBoardTask(boardId: string, taskId: string, request: MoveTaskRequest) {
  return apiClient.patch<void>(`/boards/${boardId}/tasks/${taskId}/position`, request)
}

export async function updateBoardTaskActiveState(boardId: string, taskId: string, isActive: boolean, version: number) {
  return apiClient.patch<void>(`/boards/${boardId}/tasks/${taskId}/active-state`, { isActive, version })
}

export async function deleteBoardTask(boardId: string, taskId: string, version: number) {
  return apiClient.delete<void>(`/boards/${boardId}/tasks/${taskId}?version=${version}`)
}

export async function getBoardWorkspace(projectId: string, boardId: string): Promise<BoardWorkspace> {
  const [board, columns, statuses] = await Promise.all([
    getBoardWorkspaceSummary(projectId, boardId),
    getBoardColumnsWithTasks(boardId),
    getBoardStatuses(boardId),
  ])

  return {
    board,
    columns,
    statuses,
  }
}
