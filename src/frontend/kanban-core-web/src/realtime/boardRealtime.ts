import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { loadAuthSession } from '../auth/authStorage'
import { env } from '../lib/env'

export const TASK_COMMENTS_CHANGED_EVENT = 'TaskCommentsChanged'
export const BOARD_TASKS_CHANGED_EVENT = 'BoardTasksChanged'
export const BOARD_CHANGED_EVENT = 'BoardResourceChanged'
export const BOARD_STATUSES_CHANGED_EVENT = 'BoardStatusesChanged'
export const BOARD_COLUMNS_CHANGED_EVENT = 'BoardColumnsChanged'
export const BOARD_SUBSCRIPTION_REVOKED_EVENT = 'BoardSubscriptionRevoked'

export type BoardResourceChanged = {
  eventId: string
  boardId: string
  resourceType: string
  resourceId: string | null
  changeType: string
  occurredAt: string
}

export type BoardColumnsChanged = {
  projectId: string
  boardId: string
  reason: string
}

export type BoardStatusesChanged = {
  projectId: string
  boardId: string
  reason: string
}

export type BoardTasksChanged = {
  projectId: string
  boardId: string
  taskId: string
  reason: string
}

export type TaskCommentsChanged = {
  projectId: string
  boardId: string
  taskId: string
  reason: 'created' | 'updated' | 'deleted'
}

export type BoardInvalidation =
  | { reason: 'comments-change'; notification: TaskCommentsChanged }
  | { reason: 'tasks-change'; notification: BoardTasksChanged }
  | { reason: 'statuses-change'; notification: BoardStatusesChanged }
  | { reason: 'change'; notification: BoardResourceChanged }
  | { reason: 'columns-change'; notification: BoardColumnsChanged }
  | { reason: 'reconnected'; boardId: string }
  | { reason: 'subscription-unavailable'; boardId: string }

type Listener = (invalidation: BoardInvalidation) => void
type Connection = Pick<HubConnection, 'state' | 'start' | 'stop' | 'invoke' | 'on' | 'off' | 'onreconnecting' | 'onreconnected' | 'onclose'>
type Logger = (event: string, boardId: string | null) => void
const RECENT_EVENT_LIMIT = 128
const RECONNECT_DELAYS_MS = [0, 2000, 10000, 30000]

export function kanbanHubUrl(apiBaseUrl: string) {
  return `${apiBaseUrl.replace(/\/+$/, '')}/hubs/kanban`
}

export class BoardRealtimeService {
  private readonly listeners = new Map<Listener, number>()
  private readonly recentEvents = new Set<string>()
  private queue: Promise<void> = Promise.resolve()
  private connectionRevision = 0
  private desiredConnected = false
  private activeBoard: string | null = null
  private joinedBoard: string | null = null
  private handlerRegistered = false
  private readonly connection: Connection
  private readonly log: Logger

  constructor(connection: Connection, log: Logger = (event, boardId) => {
    console.info(`[Kanban realtime] ${event}`, { boardId })
  }) {
    this.connection = connection
    this.log = log
    connection.onreconnecting(() => {
      this.connectionRevision++
      this.joinedBoard = null
      this.log('reconnecting', this.activeBoard)
    })
    connection.onreconnected(() => {
      const revision = this.connectionRevision
      void this.enqueue(async () => {
        if (!this.desiredConnected || revision !== this.connectionRevision) return
        try {
          await this.syncBoard()
          if (!this.desiredConnected || revision !== this.connectionRevision
            || this.connection.state !== HubConnectionState.Connected
            || this.joinedBoard !== this.activeBoard) return
          this.log('reconnected', this.activeBoard)
          if (this.activeBoard) this.emit({ reason: 'reconnected', boardId: this.activeBoard })
        } catch {
          if (!this.desiredConnected || revision !== this.connectionRevision) return
          this.log('board re-subscription failed', this.activeBoard)
          this.invalidateSubscription()
          // Never leave a healthy-looking connection subscribed to an outdated board.
          await this.connection.stop()
        }
      }).catch(() => this.log('reconnection failed', this.activeBoard))
    })
    connection.onclose(() => {
      this.joinedBoard = null
      this.log('disconnected; reconnect attempts ended or connection stopped', this.activeBoard)
    })
  }

  private enqueue(operation: () => Promise<void>) {
    const pending = this.queue.then(operation)
    this.queue = pending.catch(() => undefined)
    return pending
  }

  private emit(invalidation: BoardInvalidation) {
    for (const listener of this.listeners.keys()) {
      try {
        listener(invalidation)
      } catch {
        this.log('notification subscriber failed', this.activeBoard)
      }
    }
  }

  private readonly handleChange = (notification: BoardResourceChanged) => {
    if (!this.desiredConnected || !this.activeBoard || notification.boardId.toLowerCase() !== this.activeBoard) return
    if (this.recentEvents.has(notification.eventId)) return
    this.recentEvents.add(notification.eventId)
    if (this.recentEvents.size > RECENT_EVENT_LIMIT) {
      const oldest = this.recentEvents.values().next().value
      if (oldest) this.recentEvents.delete(oldest)
    }
    // Includes the sender. Consumers reload REST state; they never append this payload.
    this.emit({ reason: 'change', notification })
  }

  private invalidateSubscription() {
    this.joinedBoard = null
    if (this.activeBoard) this.emit({ reason: 'subscription-unavailable', boardId: this.activeBoard })
  }

  private readonly handleColumnsChange = (notification: BoardColumnsChanged) => {
    if (!this.desiredConnected || !this.activeBoard || notification.boardId.toLowerCase() !== this.activeBoard) return
    this.emit({ reason: 'columns-change', notification })
  }

  private readonly handleCommentsChange = (notification: TaskCommentsChanged) => {
    if (!this.desiredConnected || !this.activeBoard || notification.boardId.toLowerCase() !== this.activeBoard) return
    this.emit({ reason: 'comments-change', notification })
  }

  private readonly handleTasksChange = (notification: BoardTasksChanged) => {
    if (!this.desiredConnected || !this.activeBoard || notification.boardId.toLowerCase() !== this.activeBoard) return
    this.emit({ reason: 'tasks-change', notification })
  }

  private readonly handleStatusesChange = (notification: BoardStatusesChanged) => {
    if (!this.desiredConnected || !this.activeBoard || notification.boardId.toLowerCase() !== this.activeBoard) return
    this.emit({ reason: 'statuses-change', notification })
  }

  private readonly handleRevoked = (boardId: string) => {
    if (!this.desiredConnected || boardId.toLowerCase() !== this.activeBoard) return
    this.invalidateSubscription()
    void this.disconnect().catch(() => { /* Safe diagnostics are logged by disconnect. */ })
  }

  private async syncBoard() {
    const revision = this.connectionRevision
    // Navigation can change the desired board during either hub invocation.
    // Finish restoring the latest subscription before announcing reconciliation.
    while (this.desiredConnected && revision === this.connectionRevision
      && this.connection.state === HubConnectionState.Connected) {
      if (this.joinedBoard && this.joinedBoard !== this.activeBoard) {
        try {
          await this.connection.invoke('LeaveBoard', this.joinedBoard)
        } catch (error) {
          if (revision !== this.connectionRevision) return
          throw error
        }
        if (revision !== this.connectionRevision) return
        this.joinedBoard = null
        continue
      }
      const board = this.activeBoard
      if (!board || this.joinedBoard === board) return
      try {
        await this.connection.invoke('JoinBoard', board)
      } catch (error) {
        if (revision !== this.connectionRevision) return
        // An obsolete board's access failure must not revoke the new workspace.
        if (board !== this.activeBoard) continue
        throw error
      }
      if (revision !== this.connectionRevision) return
      this.joinedBoard = board
    }
  }

  connect() {
    this.desiredConnected = true
    const revision = this.connectionRevision
    return this.enqueue(async () => {
      if (!this.desiredConnected || revision !== this.connectionRevision) return
      if (!this.handlerRegistered) {
        this.connection.on(TASK_COMMENTS_CHANGED_EVENT, this.handleCommentsChange)
        this.connection.on(BOARD_TASKS_CHANGED_EVENT, this.handleTasksChange)
        this.connection.on(BOARD_CHANGED_EVENT, this.handleChange)
        this.connection.on(BOARD_COLUMNS_CHANGED_EVENT, this.handleColumnsChange)
        this.connection.on(BOARD_STATUSES_CHANGED_EVENT, this.handleStatusesChange)
        this.connection.on(BOARD_SUBSCRIPTION_REVOKED_EVENT, this.handleRevoked)
        this.handlerRegistered = true
      }
      try {
        if (this.connection.state === HubConnectionState.Disconnected) {
          await this.connection.start()
          if (revision !== this.connectionRevision) return
          this.log('connected', this.activeBoard)
        }
        await this.syncBoard()
      } catch {
        // Intentional cleanup cancels startup even if a newer mount already wants to connect.
        if (revision !== this.connectionRevision) return
        this.log('connection or subscription failed', this.activeBoard)
        throw new Error('Realtime connection unavailable.')
      }
    })
  }

  disconnect() {
    this.connectionRevision++
    this.desiredConnected = false
    this.activeBoard = null
    this.recentEvents.clear()
    // Interrupt startup now; waiting behind start() would prevent transport cancellation.
    // Capture failure as a value so rejection cannot go unhandled before queued cleanup runs.
    const stopped = this.connection.stop().then(() => true, () => false)
    return this.enqueue(async () => {
      try {
        if (!await stopped) throw new Error('Realtime disconnect failed.')
      } catch {
        this.log('disconnect failed', null)
        throw new Error('Realtime disconnect failed.')
      } finally {
        this.joinedBoard = null
        if (this.handlerRegistered) {
          this.connection.off(TASK_COMMENTS_CHANGED_EVENT, this.handleCommentsChange)
          this.connection.off(BOARD_TASKS_CHANGED_EVENT, this.handleTasksChange)
          this.connection.off(BOARD_CHANGED_EVENT, this.handleChange)
          this.connection.off(BOARD_COLUMNS_CHANGED_EVENT, this.handleColumnsChange)
          this.connection.off(BOARD_STATUSES_CHANGED_EVENT, this.handleStatusesChange)
          this.connection.off(BOARD_SUBSCRIPTION_REVOKED_EVENT, this.handleRevoked)
          this.handlerRegistered = false
        }
      }
    })
  }

  joinBoard(boardId: string) {
    const normalizedBoardId = boardId.toLowerCase()
    if (this.activeBoard !== normalizedBoardId) this.recentEvents.clear()
    this.activeBoard = normalizedBoardId
    return this.enqueue(async () => {
      try {
        await this.syncBoard()
      } catch {
        this.log('board join failed', boardId)
        this.invalidateSubscription()
        throw new Error('Board subscription unavailable.')
      }
    })
  }

  leaveBoard(boardId: string) {
    if (this.activeBoard === boardId.toLowerCase()) {
      this.activeBoard = null
      this.recentEvents.clear()
    }
    return this.enqueue(async () => {
      try {
        await this.syncBoard()
      } catch {
        this.log('board leave failed', boardId)
        throw new Error('Board subscription unavailable.')
      }
    })
  }

  subscribe(listener: Listener) {
    this.listeners.set(listener, (this.listeners.get(listener) ?? 0) + 1)
    let subscribed = true
    return () => {
      if (!subscribed) return
      subscribed = false
      const count = this.listeners.get(listener) ?? 0
      if (count <= 1) this.listeners.delete(listener)
      else this.listeners.set(listener, count - 1)
    }
  }
}

export function createBoardRealtimeService() {
  const connection = new HubConnectionBuilder()
    .withUrl(kanbanHubUrl(env.apiBaseUrl), { accessTokenFactory: () => loadAuthSession()?.token ?? '' })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: context => {
      if (context.previousRetryCount >= RECONNECT_DELAYS_MS.length) {
        console.info('[Kanban realtime] reconnect attempts exhausted')
        return null
      }
      return RECONNECT_DELAYS_MS[context.previousRetryCount]
    } })
    // Library error messages can contain request URLs. Our lifecycle diagnostics omit them.
    .configureLogging(LogLevel.None)
    .build()
  return new BoardRealtimeService(connection)
}
