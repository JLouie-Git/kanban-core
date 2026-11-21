import { useLayoutEffect, useRef, type RefObject } from 'react'
import { ErrorState } from '../../components/StateComponents'

type DashboardSectionErrorProps = {
  title: string
  message: string
  isRetrying: boolean
  headingRef: RefObject<HTMLHeadingElement | null>
  onRetry: () => void
}

export function DashboardSectionError({ title, message, isRetrying, headingRef, onRetry }: DashboardSectionErrorProps) {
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
      className={isRetrying ? 'dashboard-section-error-retrying' : undefined}
      message={(
        <span className="dashboard-section-error-message">
          <span className="dashboard-section-error-detail" aria-hidden={isRetrying}>{message}</span>
          <span className="sr-only" role="status">{isRetrying ? 'Retrying…' : null}</span>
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
