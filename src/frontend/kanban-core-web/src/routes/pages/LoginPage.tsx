import { useState, type FormEvent } from 'react'
import {
  Link,
  Navigate,
  useLocation,
  useNavigate,
  type Location,
} from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'

type LoginLocationState = {
  from?: Location
  registrationComplete?: boolean
}

export function LoginPage() {
  const location = useLocation()
  const navigate = useNavigate()
  const { login, status } = useAuth()
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [errorMessage, setErrorMessage] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)

  const returnLocation = (location.state as LoginLocationState | null)?.from
  const from = returnLocation
    ? `${returnLocation.pathname}${returnLocation.search}${returnLocation.hash}`
    : '/profile'

  if (status === 'authenticated') {
    return <Navigate to={from} replace />
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setErrorMessage('')
    setIsSubmitting(true)

    try {
      await login({ identifier, password })
      navigate(from, { replace: true })
    } catch (error) {
      setErrorMessage(
        error instanceof Error
          ? error.message
          : 'Unable to sign in with those credentials.',
      )
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <section className="auth-card auth-panel" aria-labelledby="login-title">
      <div>
        <p className="eyebrow">KanbanCore</p>
        <h1 id="login-title">Sign in to KanbanCore</h1>
        <p className="intro">
          Access your boards, projects, and profile with your workspace account.
        </p>
      </div>

      <form className="auth-form" onSubmit={handleSubmit}>
        {(location.state as LoginLocationState | null)?.registrationComplete && (
          <p role="status">Your account is ready. Sign in to continue.</p>
        )}
        {errorMessage ? (
          <p className="form-error" role="alert">
            {errorMessage}
          </p>
        ) : null}

        <div className="auth-field">
          <label htmlFor="identifier">Email or username</label>
          <input
            id="identifier"
            type="text"
            name="identifier"
            autoComplete="username"
            value={identifier}
            onChange={(event) => setIdentifier(event.target.value)}
            required
          />
        </div>

        <div className="auth-field">
          <div className="auth-field-heading">
            <label htmlFor="password">Password</label>
            <Link className="auth-recovery-link" to="/forgot-password">
              Forgot your password?
            </Link>
          </div>
          <input
            id="password"
            type="password"
            name="password"
            autoComplete="current-password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            required
          />
        </div>

        <button type="submit" disabled={isSubmitting}>
          {isSubmitting ? 'Signing in...' : 'Sign in'}
        </button>

        <p className="auth-switch auth-switch-centered">
          Need an account? <Link to="/register">Create one</Link>
        </p>
      </form>
    </section>
  )
}
