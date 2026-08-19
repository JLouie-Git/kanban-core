import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  createBoardTask,
  getBoardTask,
  getBoardTasks,
  moveBoardTask,
  updateBoardTask,
} from '@app/boards/boardWorkspaceApi'
import { ApiError } from '@app/lib/api'

function jsonResponse(body: unknown, init: ResponseInit = {}) {
  return new Response(JSON.stringify(body), {
    ...init,
    headers: {
      'content-type': 'application/json',
      ...init.headers,
    },
  })
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('board workspace task API', () => {
  it('lists tasks for a board column', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse([
        {
          id: 'task-1',
          boardId: 'board-1',
          columnId: 'column-1',
          statusId: 'status-1',
          title: 'Design API',
          assigneeUserId: null,
          order: 1,
          dueDate: '2026-07-09T00:00:00Z',
        },
      ]),
    )
    vi.stubGlobal('fetch', fetcher)

    await expect(getBoardTasks('board-1', 'column-1')).resolves.toHaveLength(1)

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-1/tasks?columnId=column-1',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('gets task details', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({
        id: 'task-1',
        boardId: 'board-1',
        columnId: 'column-1',
        statusId: 'status-1',
        title: 'Design API',
        description: 'Add client integration.',
        assigneeUserId: null,
        order: 1,
        dueDate: '2026-07-09T00:00:00Z',
        createdAt: '2026-07-07T00:00:00Z',
        updatedAt: '2026-07-07T00:00:00Z',
        version: 3,
      }),
    )
    vi.stubGlobal('fetch', fetcher)

    await expect(getBoardTask('board-1', 'task-1')).resolves.toMatchObject({
      id: 'task-1',
      version: 3,
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-1/tasks/task-1',
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('creates tasks with the backend request contract', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse({
        id: 'task-1',
        boardId: 'board-1',
        columnId: 'column-1',
        statusId: 'status-1',
        title: 'Design API',
        description: null,
        assigneeUserId: null,
        assigneeDisplayName: null,
        assigneeUserName: null,
        order: 2,
        dueDate: '2026-07-09T00:00:00Z',
        createdAt: '2026-07-07T00:00:00Z',
        updatedAt: '2026-07-07T00:00:00Z',
        version: 1,
      }),
    )
    vi.stubGlobal('fetch', fetcher)

    const task = await createBoardTask('board-1', {
      columnId: 'column-1',
      title: 'Design API',
      description: null,
      assigneeUserId: null,
      order: 2,
      statusId: 'status-1',
      dueDate: '2026-07-09T00:00:00Z',
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-1/tasks',
      expect.objectContaining({
        body: JSON.stringify({
          columnId: 'column-1',
          title: 'Design API',
          description: null,
          assigneeUserId: null,
          order: 2,
          statusId: 'status-1',
          dueDate: '2026-07-09T00:00:00Z',
        }),
        method: 'POST',
      }),
    )
    expect(task.assigneeDisplayName).toBeNull()
    expect(task.assigneeUserName).toBeNull()
  })

  it('updates task details with versioned requests', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(null, { status: 204 }),
    )
    vi.stubGlobal('fetch', fetcher)

    await updateBoardTask('board-1', 'task-1', {
      title: 'Updated task',
      description: 'Ready for review.',
      assigneeUserId: 'user-1',
      statusId: 'status-2',
      dueDate: '2026-07-10T00:00:00Z',
      version: 4,
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-1/tasks/task-1',
      expect.objectContaining({
        body: JSON.stringify({
          title: 'Updated task',
          description: 'Ready for review.',
          assigneeUserId: 'user-1',
          statusId: 'status-2',
          dueDate: '2026-07-10T00:00:00Z',
          version: 4,
        }),
        method: 'PUT',
      }),
    )
  })

  it('moves tasks through the position endpoint', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(null, { status: 204 }),
    )
    vi.stubGlobal('fetch', fetcher)

    await moveBoardTask('board-1', 'task-1', {
      targetColumnId: 'column-2',
      order: 1,
      version: 5,
    })

    expect(fetcher).toHaveBeenCalledWith(
      'https://localhost:7195/api/boards/board-1/tasks/task-1/position',
      expect.objectContaining({
        body: JSON.stringify({
          targetColumnId: 'column-2',
          order: 1,
          version: 5,
        }),
        method: 'PATCH',
      }),
    )
  })

  it('surfaces task validation errors through the shared API error pattern', async () => {
    const fetcher = vi.fn<typeof fetch>().mockResolvedValue(
      jsonResponse(
        {
          title: 'Validation failed',
          errors: {
            title: ['Task title is required.'],
          },
        },
        { status: 400, statusText: 'Bad Request' },
      ),
    )
    vi.stubGlobal('fetch', fetcher)

    await expect(
      createBoardTask('board-1', {
        columnId: 'column-1',
        title: '',
        description: null,
        assigneeUserId: null,
        order: 1,
        statusId: 'status-1',
        dueDate: '2026-07-09T00:00:00Z',
      }),
    ).rejects.toMatchObject({
      name: 'ApiError',
      message: 'Validation failed',
      status: 400,
      details: {
        title: 'Validation failed',
        errors: {
          title: ['Task title is required.'],
        },
      },
    } satisfies Partial<ApiError>)
  })
})
