import type { BoardTaskDetails } from './boardWorkspaceApi'

export type TaskDraft = {
  assigneeUserId: string
  columnId: string
  description: string
  dueDate: string
  statusId: string
  title: string
}

export const taskDraftFields: { key: keyof TaskDraft; label: string }[] = [
  { key: 'title', label: 'Title' },
  { key: 'description', label: 'Description' },
  { key: 'assigneeUserId', label: 'Assignee' },
  { key: 'columnId', label: 'Column' },
  { key: 'statusId', label: 'Status' },
  { key: 'dueDate', label: 'Due date' },
]

export const taskServerFields = [
  { key: 'outcome', label: 'Outcome' },
  { key: 'finishedAt', label: 'Finished at' },
  { key: 'isActive', label: 'Active state' },
  { key: 'order', label: 'Order' },
  { key: 'updatedAt', label: 'Updated' },
] as const

export function toTaskDraft(task: BoardTaskDetails): TaskDraft {
  return {
    title: task.title,
    description: task.description ?? '',
    assigneeUserId: task.assigneeUserId ?? '',
    columnId: task.columnId,
    statusId: task.statusId,
    dueDate: task.dueDate.slice(0, 10),
  }
}

export function compareTaskDraft(original: TaskDraft, draft: TaskDraft, server: TaskDraft) {
  return taskDraftFields.map(field => ({
    ...field,
    original: original[field.key],
    draft: draft[field.key],
    server: server[field.key],
    userChanged: draft[field.key] !== original[field.key],
    serverChanged: server[field.key] !== original[field.key],
    conflict: draft[field.key] !== original[field.key]
      && server[field.key] !== original[field.key]
      && draft[field.key] !== server[field.key],
  })).filter(field => field.userChanged || field.serverChanged)
}

export function mergeTaskDraft(
  original: TaskDraft,
  draft: TaskDraft,
  server: TaskDraft,
  choices: Partial<Record<keyof TaskDraft, 'draft' | 'server'>>,
): TaskDraft {
  const merged = { ...server }
  for (const field of compareTaskDraft(original, draft, server)) {
    if (field.conflict && !choices[field.key]) throw new Error('Resolve every conflicting field before applying updates.')
    if (field.conflict ? choices[field.key] === 'draft' : field.userChanged) merged[field.key] = field.draft
  }
  return merged
}
