import { useCallback } from 'react'
import { Link, useParams } from 'react-router-dom'
import {
  getBoardWorkspace,
  type BoardStatus,
  type BoardTask,
  type BoardWorkspace,
} from '../../boards/boardWorkspaceApi'
import { EmptyState, ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import { useRequestQuery } from '../../lib/requestState'

const BOARD_COLUMN_PLACEHOLDERS = ['Todo', 'In Progress', 'Done'] as const

function toReadableBoardWorkspaceError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 403) {
      return 'You do not have permission to view this board.'
    }

    if (error.status === 404) {
      return 'This board could not be loaded.'
    }

    if (error.status === 409) {
      return error.message || 'This board is unavailable in the current project state.'
    }

    return error.message || 'Unable to load this board. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function formatBoardStatus(value: string | null | undefined) {
  if (!value) {
    return 'Unknown'
  }

  return value
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
}

function formatScheduleDate(value: string | null | undefined) {
  return value ? new Date(value).toLocaleDateString(undefined, { timeZone: 'UTC' }) : 'Not set'
}

function getTaskStatusName(task: BoardTask, statuses: BoardStatus[]) {
  return statuses.find(status => status.id === task.statusId)?.name ?? 'Status not set'
}

function sortByOrder<T extends { order: number }>(items: T[]) {
  return [...items].sort((first, second) => first.order - second.order)
}

function BoardTaskCard({ statuses, task }: { statuses: BoardStatus[], task: BoardTask }) {
  return (
    <article className="board-task-card" aria-label={task.title}>
      <h3>{task.title}</h3>
      <dl className="board-task-meta">
        <div>
          <dt>Status</dt>
          <dd>{getTaskStatusName(task, statuses)}</dd>
        </div>
        <div>
          <dt>Due</dt>
          <dd>{formatScheduleDate(task.dueDate)}</dd>
        </div>
      </dl>
    </article>
  )
}

function BoardTaskPlaceholder({ label }: { label: string }) {
  return (
    <article className="board-task-card board-task-placeholder" aria-label={label}>
      <h3>{label}</h3>
      <div className="board-placeholder-lines" aria-hidden="true">
        <span />
        <span />
      </div>
    </article>
  )
}

function BoardColumnPreview() {
  return (
    <section className="board-column-board board-column-preview" aria-label="Board layout preview">
      {BOARD_COLUMN_PLACEHOLDERS.map((columnName, index) => (
        <section className="board-column-lane" key={columnName} aria-labelledby={`board-preview-column-${index}`}>
          <header className="board-column-header">
            <h2 id={`board-preview-column-${index}`}>{columnName}</h2>
            <span>0 tasks</span>
          </header>
          <div className="board-task-list" aria-label={`${columnName} preview tasks`}>
            <BoardTaskPlaceholder label="Task placeholder" />
            <BoardTaskPlaceholder label="Plan item placeholder" />
          </div>
        </section>
      ))}
    </section>
  )
}

export function BoardPage() {
  const { projectId, boardId } = useParams()
  const loadBoardWorkspace = useCallback(async () => {
    if (!projectId || !boardId) {
      throw new Error('Board route parameters are missing.')
    }

    return getBoardWorkspace(projectId, boardId)
  }, [boardId, projectId])
  const {
    data: workspace,
    error,
    isLoading,
    reload,
  } = useRequestQuery<BoardWorkspace>({
    clearDataOnLoad: true,
    enabled: Boolean(projectId && boardId),
    getErrorMessage: toReadableBoardWorkspaceError,
    load: loadBoardWorkspace,
  })
  const board = workspace?.board
  const columns = workspace ? sortByOrder(workspace.columns) : []

  return (
    <main className="board-workspace-page" aria-labelledby="board-workspace-title">
      <header className="board-workspace-header">
        <div className="board-workspace-title-group">
          <Link className="board-workspace-back-link" to={projectId ? `/projects/${projectId}` : '/projects'}>
            <span aria-hidden="true">←</span>
            Back to project
          </Link>
          <h1 id="board-workspace-title">{board?.name ?? 'Board'}</h1>
        </div>
        {board ? (
          <div className="board-workspace-status-stack" aria-label="Board state">
            {board.isActive ? (
              <span className="member-badge board-workspace-status">
                {formatBoardStatus(board.status)}
              </span>
            ) : null}
            <span className={`member-badge board-active-${board.isActive ? 'active' : 'inactive'}`}>
              {board.isActive ? 'Active' : 'Inactive'}
            </span>
          </div>
        ) : null}
      </header>

      {isLoading && !workspace ? (
        <LoadingState
          className="board-workspace-state"
          title="Loading board"
          message="Getting columns and tasks."
        />
      ) : null}

      {!isLoading && error ? (
        <ErrorState
          className="board-workspace-state"
          title="Board unavailable"
          message={error}
          onRetry={() => void reload()}
        />
      ) : null}

      {!isLoading && !error && workspace && columns.length === 0 ? (
        <section className="board-workspace-empty">
          <EmptyState
            className="board-workspace-state"
            title="No columns yet"
            message="Columns created for this board will appear here as task lanes."
          />
          <BoardColumnPreview />
        </section>
      ) : null}

      {!error && workspace && columns.length > 0 ? (
        <section className="board-column-board" aria-label="Board columns">
          {columns.map(column => {
            const tasks = sortByOrder(column.tasks)

            return (
              <section className="board-column-lane" key={column.id} aria-labelledby={`board-column-${column.id}`}>
                <header className="board-column-header">
                  <h2 id={`board-column-${column.id}`}>{column.name}</h2>
                  <span>{tasks.length} task{tasks.length === 1 ? '' : 's'}</span>
                </header>
                <div className="board-task-list" aria-label={`${column.name} tasks`}>
                  {tasks.length > 0 ? (
                    tasks.map(task => (
                      <BoardTaskCard key={task.id} statuses={workspace.statuses} task={task} />
                    ))
                  ) : (
                    <div className="board-task-placeholder-stack">
                      <BoardTaskPlaceholder label="Task placeholder" />
                      <BoardTaskPlaceholder label="Drop tasks here" />
                    </div>
                  )}
                </div>
              </section>
            )
          })}
        </section>
      ) : null}
    </main>
  )
}
