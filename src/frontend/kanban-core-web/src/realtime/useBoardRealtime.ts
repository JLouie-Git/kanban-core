import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../auth/useAuth'
import { createBoardRealtimeService, type BoardInvalidation } from './boardRealtime'

// Mount once for the active workspace. Consumers invalidate/refetch REST queries on every hint,
// including self-originating hints and reconnections; payloads are never entity mutations.
export function useBoardRealtime(boardId: string | undefined, onInvalidate?: (event: BoardInvalidation) => void) {
  const { status, sessionGeneration } = useAuth()
  const [service] = useState(createBoardRealtimeService)
  const listener = useRef(onInvalidate)
  useEffect(() => { listener.current = onInvalidate }, [onInvalidate])

  useEffect(() => {
    if (status !== 'authenticated' || !boardId) return
    const unsubscribe = service.subscribe(event => listener.current?.(event))
    // Queue both immediately so an unmount cannot be followed by a late .then(connect).
    void Promise.all([service.connect(), service.joinBoard(boardId)])
      .catch(() => { /* The service logs safe diagnostics; REST remains available. */ })
    return () => {
      unsubscribe()
      void service.disconnect().catch(() => { /* Already logged by the service. */ })
    }
  }, [boardId, service, status, sessionGeneration])
}
