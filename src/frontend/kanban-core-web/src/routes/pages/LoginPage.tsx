export function LoginPage() {
  return (
    <section className="page-panel auth-panel" aria-labelledby="login-title">
      <div>
        <p className="eyebrow">Public route</p>
        <h1 id="login-title">Sign in to KanbanCore</h1>
        <p className="intro">
          This page is available outside the authenticated app layout and is
          ready for the real login form.
        </p>
      </div>

      <form className="login-form">
        <div className="form-field">
          <label htmlFor="identifier">
          Email or username
          </label>
          <input
            id="identifier"
            type="text"
            name="identifier"
            autoComplete="username"
          />
        </div>

        <div className="form-field">
          <label htmlFor="password">Password</label>
          <input
            id="password"
            type="password"
            name="password"
            autoComplete="current-password"
          />
        </div>

        <button type="button">Sign in</button>
      </form>
    </section>
  )
}
