import { Link, type To } from 'react-router-dom'
import type { Ref } from 'react'

type DrawerReturnActionProps = {
  label: string
  onReturn: () => void
  disabled?: boolean
  ref?: Ref<HTMLButtonElement>
}

export function DrawerReturnAction({ label, onReturn, disabled, ref }: DrawerReturnActionProps) {
  return <>
    <span className="project-side-action-separator" aria-hidden="true" />
    <button ref={ref} type="button" className="project-side-action" aria-label={label} title="Return" disabled={disabled} onClick={onReturn}>
      <svg className="project-side-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
        <rect x="3" y="3" width="18" height="18" rx="2" />
        <path d="M9 3v18" />
        <path d="m16 15-3-3 3-3" />
      </svg>
    </button>
  </>
}

export function DrawerDetailsLink({ to, label = 'View Details' }: { to: To; label?: string }) {
  return <Link className="project-side-action board-rail-open-action" to={to} aria-label={label} title={label}>
    <svg className="project-side-action-icon" aria-hidden="true" focusable="false" viewBox="0 0 24 24">
      <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8Z" />
      <path d="M14 2v6h6" />
      <circle cx="10.5" cy="14.5" r="2.5" />
      <path d="m12.5 16.5 3 3" />
    </svg>
  </Link>
}
