import { Link } from 'react-router-dom'
import { EmptyState } from '../../components/StateComponents'

export function NotFoundPage() {
  return (
    <main className="public-layout">
      <section className="page-panel not-found-panel" aria-labelledby="not-found-title">
        <p className="eyebrow">404</p>
        <EmptyState
          titleId="not-found-title"
          title="Page not found"
          message="The route does not exist yet. Use the app navigation or return to the profile page."
          action={(
            <Link className="button-link" to="/profile">
              Go to profile
            </Link>
          )}
        />
      </section>
    </main>
  )
}
