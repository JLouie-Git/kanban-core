import { Link } from 'react-router-dom'

export function NotFoundPage() {
  return (
    <main className="public-layout">
      <section className="page-panel not-found-panel" aria-labelledby="not-found-title">
        <p className="eyebrow">404</p>
        <h1 id="not-found-title">Page not found</h1>
        <p className="intro">
          The route does not exist yet. Use the app navigation or return to the
          profile page.
        </p>
        <Link className="button-link" to="/profile">
          Go to profile
        </Link>
      </section>
    </main>
  )
}
