import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { EmptyState } from '../../components/StateComponents'

export function NotFoundPage() {
  const { status } = useAuth()
  const isAuthenticated = status === 'authenticated'
  const actionTarget = isAuthenticated ? '/profile' : '/login'
  const actionLabel = isAuthenticated ? 'Go to profile' : 'Go to login'

  return (
    <main className="public-layout">
      <section className="page-panel not-found-panel" aria-labelledby="not-found-title">
        <p className="eyebrow">404</p>
        <EmptyState
          titleId="not-found-title"
          title="Page not found"
          message="The route does not exist yet. Use the app navigation or return to a known page."
          action={(
            <Link className="button-link" to={actionTarget}>
              {actionLabel}
            </Link>
          )}
        />
      </section>
    </main>
  )
}
