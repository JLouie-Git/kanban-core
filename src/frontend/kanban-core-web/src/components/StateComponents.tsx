import type { ReactNode } from 'react'

type StateComponentProps = {
  title: string
  message?: string
  className?: string
  titleId?: string
}

type LoadingStateProps = StateComponentProps & {
  label?: string
}

type EmptyStateProps = StateComponentProps & {
  action?: ReactNode
}

type ErrorStateProps = Omit<StateComponentProps, 'message'> & {
  message?: ReactNode
  retryLabel?: string
  onRetry?: () => void
  action?: ReactNode
}

function getStateClassName(kind: string, className?: string) {
  return ['state-panel', `state-panel-${kind}`, className]
    .filter(Boolean)
    .join(' ')
}

export function LoadingIndicator({ active = true, announce = true, label, id }: {
  active?: boolean
  announce?: boolean
  label: string
  id?: string
}) {
  return (
    <span
      id={id}
      className="loading-indicator"
      role={announce ? 'status' : undefined}
      aria-label={active && announce ? label : undefined}
      aria-hidden={!active}
      title={active ? label : undefined}
    >
      <span className="state-spinner" aria-hidden="true" />
      <span className="sr-only">{active && announce ? label : null}</span>
    </span>
  )
}

export function LoadingState({
  title,
  titleId,
  message,
  label = title,
  className,
}: LoadingStateProps) {
  return (
    <section
      className={getStateClassName('loading', className)}
      aria-label={label}
      aria-live="polite"
    >
      <span className="state-spinner" aria-hidden="true" />
      <div>
        <h2 id={titleId}>{title}</h2>
        {message ? <p>{message}</p> : null}
      </div>
    </section>
  )
}

export function EmptyState({
  title,
  titleId,
  message,
  action,
  className,
}: EmptyStateProps) {
  return (
    <section className={getStateClassName('empty', className)}>
      <div>
        <h2 id={titleId}>{title}</h2>
        {message ? <p>{message}</p> : null}
      </div>
      {action ? <div className="state-actions">{action}</div> : null}
    </section>
  )
}

export function ErrorState({
  title,
  titleId,
  message,
  retryLabel = 'Try again',
  onRetry,
  action,
  className,
}: ErrorStateProps) {
  return (
    <section className={getStateClassName('error', className)} role="alert">
      <div>
        <h2 id={titleId}>{title}</h2>
        {message ? <p>{message}</p> : null}
      </div>
      {onRetry || action ? (
        <div className="state-actions">
          {onRetry ? (
            <button type="button" onClick={onRetry}>
              {retryLabel}
            </button>
          ) : null}
          {action}
        </div>
      ) : null}
    </section>
  )
}
