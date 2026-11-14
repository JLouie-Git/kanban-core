import type { RefObject } from 'react'
import { ErrorState } from '../../components/StateComponents'

type AdminDashboardErrorProps = {
  title: string
  message: string
  isRetrying: boolean
  retryButtonRef: RefObject<HTMLButtonElement | null>
  onRetry: () => void
}

export function AdminDashboardError({ title, message, isRetrying, retryButtonRef, onRetry }: AdminDashboardErrorProps) {
  return (
    <ErrorState
      title={title}
      message={message}
      action={(
        <>
          <button
            ref={retryButtonRef}
            type="button"
            aria-disabled={isRetrying}
            onClick={() => {
              if (!isRetrying) {
                onRetry()
              }
            }}
          >
            Try again
          </button>
          <span className="admin-dashboard-retry-status" role="status" aria-hidden={!isRetrying}>
            Retrying…
          </span>
        </>
      )}
    />
  )
}
