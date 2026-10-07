import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { useBoardRealtime } from '@app/realtime/useBoardRealtime'

const mocks = vi.hoisted(() => ({
  auth: { status: 'authenticated', sessionGeneration: 1 },
  connect: vi.fn(async () => {}),
  joinBoard: vi.fn(async (_boardId: string) => {}),
  disconnect: vi.fn(async () => {}),
  unsubscribe: vi.fn(),
  subscribe: vi.fn(),
}))
vi.mock('@app/auth/useAuth', () => ({ useAuth: () => mocks.auth }))
vi.mock('@app/realtime/boardRealtime', () => ({ createBoardRealtimeService: () => ({
  connect: mocks.connect,
  joinBoard: mocks.joinBoard,
  disconnect: mocks.disconnect,
  subscribe: mocks.subscribe,
}) }))

beforeEach(() => {
  vi.clearAllMocks()
  mocks.auth.status = 'authenticated'
  mocks.auth.sessionGeneration = 1
  mocks.subscribe.mockReturnValue(mocks.unsubscribe)
})

describe('workspace realtime hook', () => {
  it('subscribes on mount, uses the latest listener, and cleans up on unmount', async () => {
    const first = vi.fn()
    const next = vi.fn()
    const { rerender, unmount } = renderHook(({ listener }) => useBoardRealtime('board-a', listener), {
      initialProps: { listener: first },
    })
    await act(async () => {})
    expect(mocks.joinBoard).toHaveBeenCalledWith('board-a')
    expect(mocks.connect).toHaveBeenCalledTimes(1)
    rerender({ listener: next })
    const event = { reason: 'reconnected', boardId: 'board-a' }
    mocks.subscribe.mock.calls[0][0](event)
    expect(first).not.toHaveBeenCalled()
    expect(next).toHaveBeenCalledWith(event)
    expect(mocks.subscribe).toHaveBeenCalledTimes(1)
    unmount()
    expect(mocks.unsubscribe).toHaveBeenCalledTimes(1)
    expect(mocks.disconnect).toHaveBeenCalledTimes(1)
  })

  it('disconnects before replacing board or session subscriptions and on logout', async () => {
    const { rerender } = renderHook(({ board }) => useBoardRealtime(board), { initialProps: { board: 'board-a' } })
    await act(async () => {})
    rerender({ board: 'board-b' })
    await act(async () => {})
    expect(mocks.disconnect).toHaveBeenCalledTimes(1)
    expect(mocks.joinBoard).toHaveBeenLastCalledWith('board-b')
    mocks.auth.sessionGeneration++
    rerender({ board: 'board-b' })
    await act(async () => {})
    expect(mocks.disconnect).toHaveBeenCalledTimes(2)
    mocks.auth.status = 'unauthenticated'
    rerender({ board: 'board-b' })
    expect(mocks.disconnect).toHaveBeenCalledTimes(3)
    expect(mocks.connect).toHaveBeenCalledTimes(3)
  })

  it('never reconnects after unmount while a join is still pending', async () => {
    let finishJoin: () => void = () => {}
    mocks.joinBoard.mockImplementationOnce(() => new Promise<void>(resolve => { finishJoin = resolve }))
    const { unmount } = renderHook(() => useBoardRealtime('board-a'))
    unmount()
    await act(async () => { finishJoin() })
    expect(mocks.connect).toHaveBeenCalledTimes(1)
    expect(mocks.disconnect).toHaveBeenCalledTimes(1)
  })
})
