import { useLayoutEffect, useRef, type RefObject } from 'react'
import { ErrorState } from '../../components/StateComponents'

type AdminDashboardErrorProps = {
  title: string
  message: string
  isRetrying: boolean
  headingRef: RefObject<HTMLHeadingElement | null>
  onRetry: () => void
}

export function AdminDashboardError({ title, message, isRetrying, headingRef, onRetry }: AdminDashboardErrorProps) {
  const buttonRef = useRef<HTMLButtonElement>(null)
  const movedFocusToHeading = useRef(false)

  useLayoutEffect(() => {
    if (!isRetrying && movedFocusToHeading.current) {
      movedFocusToHeading.current = false
      if (document.activeElement === headingRef.current) {
        buttonRef.current?.focus()
      }
    }
  }, [headingRef, isRetrying])

  return (
    <ErrorState
      title={title}
      className={isRetrying ? 'admin-dashboard-error-retrying admin-retry-loading-feedback' : undefined}
      message={(
        <span className="admin-dashboard-error-message">
          <span className="admin-dashboard-error-detail" aria-hidden={isRetrying}>{message}</span>
          <span role="status">{isRetrying ? 'Retrying…' : null}</span>
        </span>
      )}
      action={(
        <button
          ref={buttonRef}
          type="button"
          aria-hidden={isRetrying}
          tabIndex={isRetrying ? -1 : undefined}
          onClick={() => {
            if (isRetrying) {
              return
            }
            if (document.activeElement === buttonRef.current) {
              movedFocusToHeading.current = true
              headingRef.current?.focus()
            }
            onRetry()
          }}
        >
          Try again
        </button>
      )}
    />
  )
}
