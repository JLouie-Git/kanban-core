import { describe, expect, it, vi } from 'vitest'
import { HubConnectionBuilder, HubConnectionState, type IRetryPolicy } from '@microsoft/signalr'
import { BoardRealtimeService, BOARD_CHANGED_EVENT, TASK_COMMENTS_CHANGED_EVENT, BOARD_TASKS_CHANGED_EVENT, BOARD_COLUMNS_CHANGED_EVENT, BOARD_STATUSES_CHANGED_EVENT, BOARD_SUBSCRIPTION_REVOKED_EVENT, kanbanHubUrl, createBoardRealtimeService } from '@app/realtime/boardRealtime'

function setup() {
  let reconnecting = () => {}
  let reconnected = () => {}
  let closed = () => {}
  const handlers = new Map<string, (...args: unknown[]) => void>()
  const connection = {
    state: HubConnectionState.Disconnected,
    start: vi.fn(async () => { connection.state = HubConnectionState.Connected }),
    stop: vi.fn(async () => { connection.state = HubConnectionState.Disconnected; closed() }),
    invoke: vi.fn(async () => {}),
    on: vi.fn((event: string, callback: (...args: unknown[]) => void) => { handlers.set(event, callback) }),
    off: vi.fn((event: string) => { handlers.delete(event) }),
    onreconnecting: (callback: () => void) => { reconnecting = callback },
    onreconnected: (callback: () => void) => { reconnected = callback },
    onclose: (callback: () => void) => { closed = callback },
  }
  const log = vi.fn()
  const service = new BoardRealtimeService(connection, log)
  return { service, connection, log, emitComments: (boardId = 'board-a', taskId = 'task-a', reason = 'updated') => handlers.get(TASK_COMMENTS_CHANGED_EVENT)?.({ projectId: 'project-a', boardId, taskId, reason }), emitTasks: (boardId = 'board-a', reason = 'updated') => handlers.get(BOARD_TASKS_CHANGED_EVENT)?.({ projectId: 'project-a', boardId, taskId: 'task-a', reason }), emitStatuses: (boardId = 'board-a', reason = 'updated') => handlers.get(BOARD_STATUSES_CHANGED_EVENT)?.({ projectId: 'project-a', boardId, reason }), emitColumns: (boardId = 'board-a', reason = 'updated') => handlers.get(BOARD_COLUMNS_CHANGED_EVENT)?.({ projectId: 'project-a', boardId, reason }), revoke: (boardId: string) => handlers.get(BOARD_SUBSCRIPTION_REVOKED_EVENT)?.(boardId), emit: (boardId = 'board-a', eventId = 'event-1') => {
    handlers.get(BOARD_CHANGED_EVENT)?.({ boardId, eventId, resourceType: 'task', resourceId: 'task-1', changeType: 'updated', occurredAt: '2026-10-07T00:00:00Z' })
  }, reconnect: () => {
    connection.state = HubConnectionState.Reconnecting
    reconnecting()
    connection.state = HubConnectionState.Connected
    reconnected()
  } }
}

describe('board realtime infrastructure', () => {
  it.each(['created', 'updated', 'deleted'])('routes comment %s hints only for the subscribed board and cleans up', async reason => {
    const { service, connection, emitComments, reconnect } = setup()
    const listener = vi.fn()
    const unsubscribe = service.subscribe(listener)
    await service.joinBoard('board-a')
    await service.connect()
    emitComments('board-b', 'other-task', reason)
    expect(listener).not.toHaveBeenCalled()
    emitComments('board-a', 'task-a', reason)
    expect(listener).toHaveBeenLastCalledWith({ reason: 'comments-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason,
    } })
    reconnect()
    await vi.waitFor(() => expect(listener).toHaveBeenLastCalledWith({ reason: 'reconnected', boardId: 'board-a' }))
    unsubscribe()
    listener.mockClear()
    emitComments()
    expect(listener).not.toHaveBeenCalled()
    await service.disconnect()
    expect(connection.off).toHaveBeenCalledWith(TASK_COMMENTS_CHANGED_EVENT, expect.any(Function))
  })

  it('configures automatic reconnect with bounded retry delays', () => {
    const reconnect = vi.spyOn(HubConnectionBuilder.prototype, 'withAutomaticReconnect')
    try {
      createBoardRealtimeService()
      const policy = reconnect.mock.calls[0][0] as IRetryPolicy
      expect([0, 1, 2, 3, 4].map(previousRetryCount => policy.nextRetryDelayInMilliseconds({
        previousRetryCount, elapsedMilliseconds: 0, retryReason: new Error('Connection interrupted'),
      }))).toEqual([0, 2000, 10000, 30000, null])
    } finally {
      reconnect.mockRestore()
    }
  })

  it.each(['success', 'denied'])('restores the latest board when navigation interrupts a reconnect join: %s', async outcome => {
    const { service, connection, reconnect, emit } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    let finishJoin: () => void = () => {}
    let rejectJoin: (error: Error) => void = () => {}
    connection.invoke.mockImplementationOnce(() => new Promise<void>((resolve, reject) => {
      finishJoin = resolve
      rejectJoin = reject
    }))
    reconnect()
    await vi.waitFor(() => expect(connection.invoke).toHaveBeenCalledTimes(2))
    const navigation = service.joinBoard('board-b')
    emit('board-a', 'late-event')
    expect(refresh).not.toHaveBeenCalled()
    if (outcome === 'success') finishJoin()
    else rejectJoin(new Error('Old board access denied'))
    await navigation
    expect(connection.invoke.mock.calls).toEqual(outcome === 'success'
      ? [['JoinBoard', 'board-a'], ['JoinBoard', 'board-a'], ['LeaveBoard', 'board-a'], ['JoinBoard', 'board-b']]
      : [['JoinBoard', 'board-a'], ['JoinBoard', 'board-a'], ['JoinBoard', 'board-b']])
    expect(refresh.mock.calls).toEqual([[{ reason: 'reconnected', boardId: 'board-b' }]])
    expect(connection.stop).not.toHaveBeenCalled()
  })

  it('coalesces rapid navigation during reconnection and keeps handlers registered once', async () => {
    const { service, connection, reconnect, emitTasks } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    for (let attempt = 0; attempt < 3; attempt++) {
      reconnect()
      await Promise.all([service.joinBoard('board-b'), service.joinBoard('board-c'), service.joinBoard('board-d')])
      expect(connection.invoke).toHaveBeenLastCalledWith('JoinBoard', 'board-d')
    }
    expect(connection.invoke.mock.calls.filter(([method, board]) => method === 'JoinBoard' && board === 'board-d')).toHaveLength(3)
    expect(connection.on).toHaveBeenCalledTimes(6)
    refresh.mockClear()
    emitTasks('board-a')
    emitTasks('board-b')
    emitTasks('board-c')
    emitTasks('board-d')
    expect(refresh).toHaveBeenCalledOnce()
  })

  it('restores the new board when disconnection interrupts leaving its predecessor', async () => {
    const { service, connection, reconnect } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    let rejectLeave: (error: Error) => void = () => {}
    connection.invoke.mockImplementationOnce(() => new Promise<void>((_resolve, reject) => { rejectLeave = reject }))
    const navigation = service.joinBoard('board-b')
    await vi.waitFor(() => expect(connection.invoke).toHaveBeenLastCalledWith('LeaveBoard', 'board-a'))
    reconnect()
    rejectLeave(new Error('Transport interrupted'))
    await navigation
    await service.connect()
    expect(connection.invoke).toHaveBeenLastCalledWith('JoinBoard', 'board-b')
    expect(refresh.mock.calls).toEqual([[{ reason: 'reconnected', boardId: 'board-b' }]])
    expect(connection.stop).not.toHaveBeenCalled()
  })

  it('discards an in-flight reconnect join after cleanup and a new mount', async () => {
    const { service, connection, reconnect } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    let finishJoin: () => void = () => {}
    connection.invoke.mockImplementationOnce(() => new Promise<void>(resolve => { finishJoin = resolve }))
    reconnect()
    await vi.waitFor(() => expect(connection.invoke).toHaveBeenCalledTimes(2))
    const cleanup = service.disconnect()
    const navigation = service.joinBoard('board-b')
    const mount = service.connect()
    finishJoin()
    await Promise.all([cleanup, navigation, mount])
    expect(refresh).not.toHaveBeenCalled()
    expect(connection.invoke).toHaveBeenLastCalledWith('JoinBoard', 'board-b')
    expect(connection.invoke.mock.calls).not.toContainEqual(['LeaveBoard', 'board-a'])
  })
  it.each(['created', 'updated', 'deleted', 'reactivated', 'deactivated', 'moved', 'future-reason'])('refreshes task state for %s including repeated self notifications', async reason => {
    const { service, emitTasks, connection } = setup()
    const reload = vi.fn()
    service.subscribe(reload)
    await service.joinBoard('board-a')
    await service.connect()
    emitTasks('other-board', reason)
    expect(reload).not.toHaveBeenCalled()
    emitTasks('BOARD-A', reason)
    emitTasks('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(reload).toHaveBeenLastCalledWith({ reason: 'tasks-change', notification: {
      projectId: 'project-a', boardId: 'board-a', taskId: 'task-a', reason,
    } })
    await service.disconnect()
    emitTasks('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(connection.off).toHaveBeenCalledWith(BOARD_TASKS_CHANGED_EVENT, expect.any(Function))
  })

  it('processes task hints independently in two sessions of the same user', async () => {
    const sessions = [setup(), setup()]
    const reloads = [vi.fn(), vi.fn()]
    for (const [index, session] of sessions.entries()) {
      session.service.subscribe(reloads[index])
      await session.service.joinBoard('board-a')
      await session.service.connect()
      session.emitTasks('board-a', 'created')
    }
    for (const reload of reloads) expect(reload).toHaveBeenCalledOnce()
  })

  it.each(['created', 'updated', 'deleted', 'restored', 'reordered', 'future-reason'])('refreshes column state for %s including repeated self notifications', async reason => {
    const { service, emitColumns, connection } = setup()
    const reload = vi.fn()
    service.subscribe(reload)
    await service.joinBoard('board-a')
    await service.connect()
    emitColumns('other-board', reason)
    expect(reload).not.toHaveBeenCalled()
    emitColumns('BOARD-A', reason)
    emitColumns('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(reload).toHaveBeenLastCalledWith({ reason: 'columns-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason,
    } })
    await service.disconnect()
    emitColumns('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(connection.off).toHaveBeenCalledWith(BOARD_COLUMNS_CHANGED_EVENT, expect.any(Function))
  })

  it('processes column hints independently in two sessions of the same user', async () => {
    const sessions = [setup(), setup()]
    const reloads = [vi.fn(), vi.fn()]
    for (const [index, session] of sessions.entries()) {
      session.service.subscribe(reloads[index])
      await session.service.joinBoard('board-a')
      await session.service.connect()
      session.emitColumns('board-a', 'created')
    }
    for (const reload of reloads) expect(reload).toHaveBeenCalledOnce()
  })

  it.each(['created', 'updated', 'deleted', 'restored', 'reordered', 'future-reason'])('refreshes status state for %s including repeated self notifications', async reason => {
    const { service, emitStatuses, connection } = setup()
    const reload = vi.fn()
    service.subscribe(reload)
    await service.joinBoard('board-a')
    await service.connect()
    emitStatuses('other-board', reason)
    expect(reload).not.toHaveBeenCalled()
    emitStatuses('BOARD-A', reason)
    emitStatuses('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(reload).toHaveBeenLastCalledWith({ reason: 'statuses-change', notification: {
      projectId: 'project-a', boardId: 'board-a', reason,
    } })
    await service.disconnect()
    emitStatuses('board-a', reason)
    expect(reload).toHaveBeenCalledTimes(2)
    expect(connection.off).toHaveBeenCalledWith(BOARD_STATUSES_CHANGED_EVENT, expect.any(Function))
  })

  it('processes status hints independently in two sessions of the same user', async () => {
    const sessions = [setup(), setup()]
    const reloads = [vi.fn(), vi.fn()]
    for (const [index, session] of sessions.entries()) {
      session.service.subscribe(reloads[index])
      await session.service.joinBoard('board-a')
      await session.service.connect()
      session.emitStatuses('board-a', 'created')
    }
    for (const reload of reloads) expect(reload).toHaveBeenCalledOnce()
  })

  it('reloads REST and disconnects when the active subscription is revoked', async () => {
    const { service, connection, revoke } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    revoke('other-board')
    expect(refresh).not.toHaveBeenCalled()
    revoke('BOARD-A')
    expect(refresh).toHaveBeenCalledWith({ reason: 'subscription-unavailable', boardId: 'board-a' })
    expect(connection.stop).toHaveBeenCalledOnce()
    await service.leaveBoard('board-a')
  })
  it('uses the existing API base path for relative and absolute deployments', () => {
    expect(kanbanHubUrl('/api')).toBe('/api/hubs/kanban')
    expect(kanbanHubUrl('https://localhost:7195/api/')).toBe('https://localhost:7195/api/hubs/kanban')
  })

  it('shares concurrent connection starts and registers one transport handler', async () => {
    const { service, connection } = setup()
    await Promise.all([service.connect(), service.connect()])
    expect(connection.start).toHaveBeenCalledTimes(1)
    expect(connection.on).toHaveBeenCalledTimes(6)
  })

  it('joins only the active board and leaves its predecessor', async () => {
    const { service, connection } = setup()
    await service.connect()
    await service.joinBoard('board-a')
    await service.joinBoard('board-a')
    await service.joinBoard('board-b')
    await service.leaveBoard('board-a')
    await service.leaveBoard('board-b')
    expect(connection.invoke.mock.calls).toEqual([
      ['JoinBoard', 'board-a'], ['LeaveBoard', 'board-a'],
      ['JoinBoard', 'board-b'], ['LeaveBoard', 'board-b'],
    ])
  })

  it('restores the current board after reconnect and requests a REST refresh', async () => {
    const { service, connection, reconnect } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    reconnect()
    await service.connect() // Wait for the queued reconnect work.
    expect(connection.invoke.mock.calls).toEqual([['JoinBoard', 'board-a'], ['JoinBoard', 'board-a']])
    expect(refresh).toHaveBeenCalledWith({ reason: 'reconnected', boardId: 'board-a' })
  })

  it('deduplicates handlers and event IDs while accepting self-originating hints', async () => {
    const { service, emit } = setup()
    const refresh = vi.fn()
    const unsubscribeFirst = service.subscribe(refresh)
    const unsubscribeSecond = service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    emit()
    emit()
    emit('other-board', 'event-2')
    expect(refresh).toHaveBeenCalledTimes(1)
    expect(refresh.mock.calls[0][0].reason).toBe('change')
    unsubscribeFirst()
    unsubscribeFirst()
    emit('board-a', 'event-3')
    expect(refresh).toHaveBeenCalledTimes(2)
    unsubscribeSecond()
    emit('board-a', 'event-4')
    expect(refresh).toHaveBeenCalledTimes(2)
  })

  it('removes handlers and does not restore a board after intentional disconnect', async () => {
    const { service, connection, reconnect } = setup()
    await service.joinBoard('board-a')
    await service.connect()
    await service.disconnect()
    reconnect()
    await service.leaveBoard('board-a')
    expect(connection.off).toHaveBeenCalledTimes(6)
    expect(connection.invoke).toHaveBeenCalledTimes(1)
  })

  it('serializes cleanup and remount without duplicate starts or missing subscriptions', async () => {
    const { service, connection } = setup()
    await service.joinBoard('board-a')
    const firstMount = service.connect()
    const cleanup = service.disconnect()
    const nextBoard = service.joinBoard('board-b')
    const secondMount = service.connect()
    await Promise.all([firstMount, cleanup, nextBoard, secondMount])
    expect(connection.state).toBe(HubConnectionState.Connected)
    expect(connection.invoke).toHaveBeenLastCalledWith('JoinBoard', 'board-b')
    // The cancelled queued start never registers a handler or opens a transport.
    expect(connection.start).toHaveBeenCalledTimes(1)
    expect(connection.on).toHaveBeenCalledTimes(6)
    expect(connection.off).not.toHaveBeenCalled()
  })

  it('logs safe errors and permits a new initial connection attempt', async () => {
    const { service, connection, log } = setup()
    connection.start.mockRejectedValueOnce(new Error('https://host?access_token=SECRET'))
    await expect(service.connect()).rejects.toThrow('Realtime connection unavailable.')
    await service.connect()
    expect(JSON.stringify(log.mock.calls)).not.toContain('SECRET')
    expect(connection.on).toHaveBeenCalledTimes(6)
    expect(connection.start).toHaveBeenCalledTimes(2)
  })

  it('cancels pending startup immediately and preserves a subsequent remount', async () => {
    const { service, connection, log } = setup()
    let rejectStart: (error: Error) => void = () => {}
    let signalStarting: () => void = () => {}
    const starting = new Promise<void>(resolve => { signalStarting = resolve })
    connection.start.mockImplementationOnce(() => {
      connection.state = HubConnectionState.Connecting
      signalStarting()
      return new Promise<void>((_resolve, reject) => { rejectStart = reject })
    })
    connection.stop.mockImplementationOnce(async () => {
      connection.state = HubConnectionState.Disconnected
      rejectStart(new Error('Startup cancelled'))
    })
    await service.joinBoard('board-a')
    const firstMount = service.connect()
    await starting
    const cleanup = service.disconnect()
    // Stop must interrupt startup without waiting for the operation queue.
    expect(connection.stop).toHaveBeenCalledTimes(1)
    const nextBoard = service.joinBoard('board-b')
    const nextMount = service.connect()
    await Promise.all([firstMount, cleanup, nextBoard, nextMount])
    expect(connection.start).toHaveBeenCalledTimes(2)
    expect(connection.state).toBe(HubConnectionState.Connected)
    expect(connection.invoke.mock.calls).toEqual([['JoinBoard', 'board-b']])
    expect(connection.off).toHaveBeenCalledTimes(6)
    expect(log).not.toHaveBeenCalledWith('connection or subscription failed', expect.anything())
    await service.disconnect()
  })

  it('matches GUID casing for joins, notifications, duplicate joins, and leaves', async () => {
    const { service, connection, emit } = setup()
    const upperBoardId = 'AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE'
    const lowerBoardId = upperBoardId.toLowerCase()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.connect()
    await service.joinBoard(upperBoardId)
    emit(lowerBoardId, 'event-1')
    expect(refresh).toHaveBeenCalledTimes(1)
    emit(upperBoardId, 'event-2')
    await service.joinBoard(lowerBoardId)
    emit(lowerBoardId, 'event-1') // Changing casing must preserve the duplicate cache.
    expect(refresh).toHaveBeenCalledTimes(2)
    await service.leaveBoard(upperBoardId)
    emit(lowerBoardId, 'event-3')
    expect(refresh).toHaveBeenCalledTimes(2)
    expect(connection.invoke.mock.calls).toEqual([['JoinBoard', lowerBoardId], ['LeaveBoard', lowerBoardId]])
  })

  it('stops after a rejected reconnect subscription and requests a REST access check', async () => {
    const { service, connection, reconnect, log } = setup()
    const refresh = vi.fn()
    service.subscribe(refresh)
    await service.joinBoard('board-a')
    await service.connect()
    connection.invoke.mockRejectedValueOnce(new Error('access denied'))
    reconnect()
    await vi.waitFor(() => expect(connection.stop).toHaveBeenCalledTimes(1))
    expect(connection.stop).toHaveBeenCalledTimes(1)
    expect(refresh).toHaveBeenCalledWith({ reason: 'subscription-unavailable', boardId: 'board-a' })
    expect(log).toHaveBeenCalledWith('board re-subscription failed', 'board-a')
  })
})
